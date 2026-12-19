using Business.Configuration;
using Business.Constants;
using Business.Contracts;
using Business.Contracts.Exceptions;
using Business.Contracts.Logging;
using Business.Contracts.Payments;
using Business.Contracts.Shipment;
using Business.DTOS;
using Business.Payments.PayPal;
using Business.Payments.Shared;
using Business.Payments.Stripe;
using Business.Rules;
using Business.Services.Shipment.ManageShipmentsState;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using WebApi.Hubs;
using WebApi.Security;

namespace WebApi.Controllers
{
    /// <summary>
    /// Payment endpoints (PayPal JS SDK + Stripe).
    /// Rules enforced here:
    ///  - a customer can only pay for their own shipment (Admin may pay for anyone);
    ///  - the amount is checked against the price the SERVER calculates, never trusted from the client;
    ///  - refunds are Admin only;
    ///  - SignalR messages go only to the shipment owner and to staff, never to everybody;
    ///  - unexpected errors are logged on the server and a generic message goes to the client.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class PaymentController : ControllerBase
    {
        private const decimal AmountTolerance = 0.01m;

        private readonly IShipmentQuery _shipmentQuery;
        private readonly IPaymentMethods _paymentMethods;
        private readonly IPaymentTransactionService _paymentTransactionService;
        private readonly PaymentGatewayOptions _paymentOptions;
        private readonly ILogger<PaymentController> _logger;
        private readonly IHubContext<NotificationHub> _hubContext;
        private readonly IShipmentStateHandlerFactory _shipmentStateHandlerFactory;
        private readonly ICurrentUser _currentUser;
        private readonly ISecurityEventLogger _securityLogger;
        public PaymentController(
            IShipmentQuery shipmentQuery,
            IPaymentMethods paymentMethods,
            IPaymentTransactionService paymentTransactionService,
            IOptions<PaymentGatewayOptions> paymentOptions,
            ILogger<PaymentController> logger,
            IHubContext<NotificationHub> hubContext,
            IShipmentStateHandlerFactory shipmentStateHandlerFactory,
            ICurrentUser currentUser,
            ISecurityEventLogger securityLogger)
        {
            _shipmentQuery = shipmentQuery;
            _paymentMethods = paymentMethods;
            _paymentTransactionService = paymentTransactionService;
            _paymentOptions = paymentOptions.Value;
            _logger = logger;
            _hubContext = hubContext;
            _shipmentStateHandlerFactory = shipmentStateHandlerFactory;
            _currentUser = currentUser;
            _securityLogger = securityLogger;
        }

        // ------------------------------------------------------------------
        // PayPal
        // ------------------------------------------------------------------

        [HttpPost("CreateOrder")]
        public async Task<IActionResult> CreateOrder([FromBody] PaymentOrderRequest request)
        {
            try
            {
                var guard = await GuardPaymentAsync(request.ShipmentId, request.PaymentMethodId, request.Amount);
                if (guard.Error != null) return guard.Error;

                var result = await _paymentTransactionService.CreateOrderAsync(request);
                if (!result.Success) return MapFailure(result, "CreateOrder");

                return Ok(new { orderId = result.OrderId, status = result.Status });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating PayPal order for shipment {ShipmentId}", request.ShipmentId);
                return Generic500("An error occurred while creating the payment order");
            }
        }

        [HttpPost("CaptureOrder")]
        public async Task<IActionResult> CaptureOrder([FromBody] PaymentCaptureRequest request)
        {
            try
            {
                var guard = await GuardPaymentAsync(request.ShipmentId, request.PaymentMethodId, request.Amount);
                if (guard.Error != null) return guard.Error;

                var result = await _paymentTransactionService.CaptureOrderAsync(request);
                if (!result.Success) return MapFailure(result, "CaptureOrder");

                await NotifyAsync(guard.Shipment!.CreatedBy, new { shipmentId = request.ShipmentId, isPaid = true });

                return Ok(new
                {
                    success = true,
                    transactionId = result.TransactionId,
                    transactionReference = result.TransactionReference,
                    status = result.Status,
                    message = result.Message
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error capturing PayPal order for shipment {ShipmentId}", request.ShipmentId);
                return Generic500("An error occurred while capturing the payment");
            }
        }

        // ------------------------------------------------------------------
        // Stripe
        // ------------------------------------------------------------------
        [HttpPost("CreateStripeIntent")]
        public async Task<IActionResult> CreateStripeIntent([FromBody] StripePaymentIntentRequest request)
        {
            try
            {
                var guard = await GuardPaymentAsync(request.ShipmentId, null, request.Amount);
                if (guard.Error != null) return guard.Error;

                var result = await _paymentTransactionService.CreateStripeIntentAsync(request);
                if (!result.Success) return MapFailure(result, "CreateStripeIntent");

                return Ok(new { clientSecret = result.ClientSecret, paymentIntentId = result.PaymentIntentId });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating Stripe PaymentIntent for shipment {ShipmentId}", request.ShipmentId);
                return Generic500("An error occurred while creating the payment intent");
            }
        }


        [HttpPost("CaptureStripe")]
        public async Task<IActionResult> CaptureStripe([FromBody] StripeCaptureRequest request)
        {
            try
            {
                // No amount comes from the client here: Stripe tells us what was really charged.
                var shipment = await LoadOwnedShipmentAsync(request.ShipmentId);
                if (shipment == null) return NotFound(new { error = "Shipment not found" });

                var payError = ShipmentPaymentRules.ValidateCanPay(shipment.IsPaid, shipment.CurrentState);
                if (payError != null) return BadRequest(new { error = payError });

                var result = await _paymentTransactionService.CaptureStripeAsync(request);
                if (!result.Success) return MapFailure(result, "CaptureStripe");

                await NotifyAsync(shipment.CreatedBy, new { shipmentId = request.ShipmentId, isPaid = true });

                return Ok(new
                {
                    success = true,
                    transactionId = result.TransactionId,
                    transactionReference = result.TransactionReference,
                    status = result.Status,
                    message = result.Message
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error capturing Stripe payment for shipment {ShipmentId}", request.ShipmentId);
                return Generic500("An error occurred while capturing the payment");
            }
        }


        // ------------------------------------------------------------------
        // Refund (Admin only, same as the UI Refund page)
        // ------------------------------------------------------------------

        [HttpPost("Refund")]
        [Authorize(Roles = $"{RoleNames.Admin}")]
        
        public async Task<IActionResult> Refund([FromBody] ShipmentRefundRequest request)
        {
            if (request == null || request.ShipmentId == Guid.Empty)
                return BadRequest(new { error = "Shipment ID is required" });

            if (string.IsNullOrWhiteSpace(request.Reason))
                return BadRequest(new { error = "Refund reason is required" });

            var shipment = await _shipmentQuery.GetByIdAsync(request.ShipmentId);
            if (shipment == null)
                return NotFound(new { error = "Shipment not found" });

            // STEP 1: move the money. This cannot be undone, so it has its own try/catch.
            PaymentTransactionDto refundedTransaction;
            try
            {
                refundedTransaction = await _paymentTransactionService.RefundPayment(request.ShipmentId, request.Reason);
            }
            catch (ArgumentException ex)
            {
                _securityLogger.LogBusinessRuleRejected(
                    SecurityEventTypes.RefundRejected,
                    _currentUser.GetLoggedInUser().ToString(),
                    User.FindFirst(ClaimTypes.Email)?.Value,
                    request.ShipmentId,
                    ex.Message,
                    HttpContext.Request.Path);
                return NotFound(new { error = "Shipment not found" });   // the detail stays in the audit log
            }
            catch (BusinessRuleException ex)
            {
                _securityLogger.LogBusinessRuleRejected(
                    SecurityEventTypes.RefundRejected,
                    _currentUser.GetLoggedInUser().ToString(),
                    User.FindFirst(ClaimTypes.Email)?.Value,
                    request.ShipmentId,
                    ex.Message,
                    HttpContext.Request.Path);
                return BadRequest(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Refund FAILED at the payment gateway for shipment {ShipmentId}", request.ShipmentId);
                return Generic500("An error occurred while refunding the payment");
            }
         

            // STEP 2: update the shipment status. If this fails the money is ALREADY refunded,
            // so we must not hide it: log it loudly and tell the admin exactly what state we are in.
            try
            {
                var dto = new ShippmentDto
                {
                    Id = request.ShipmentId,
                    CurrentState = (int)ShipmentStatusEnum.Refunded,
                    RefundReason = request.Reason
                };

                var handler = _shipmentStateHandlerFactory.GetHandler(ShipmentStatusEnum.Refunded);
                await handler.HandleState(dto);
            }
            catch (Exception ex)
            {
                _logger.LogCritical(ex,
                    "REFUND_STATE_MISMATCH: money was refunded for shipment {ShipmentId} (transaction {TransactionId}) " +
                    "but the shipment status could not be set to Refunded. Fix the status manually. Do NOT refund again.",
                    request.ShipmentId, refundedTransaction.Id);

                return StatusCode(500, new
                {
                    error = "The payment was refunded, but updating the shipment status failed. Do not refund again. Please contact support.",
                    moneyRefunded = true,
                    shipmentId = request.ShipmentId,
                    transactionId = refundedTransaction.Id
                });
            }

            await NotifyAsync(shipment.CreatedBy, new
            {
                shipmentId = request.ShipmentId,
                newState = (int)ShipmentStatusEnum.Refunded,
                statusName = "Refunded",
                isPaid = false
            });

            return Ok(new
            {
                success = true,
                shipmentId = request.ShipmentId,
                transactionId = refundedTransaction.Id,
                status = refundedTransaction.TransactionStatusName,
                message = "Payment refunded and shipment marked as Refunded successfully"
            });
        }

        // ------------------------------------------------------------------
        // Public keys (safe to expose: they are meant for the browser)
        // ------------------------------------------------------------------

        [HttpGet("GetPayPalConfig")]
        [AllowAnonymous]
        public IActionResult GetPayPalConfig()
        {
            var paypalConfig = _paymentOptions.PayPal;
            if (paypalConfig == null || string.IsNullOrEmpty(paypalConfig.ClientId))
                return BadRequest(new { error = "PayPal is not configured" });

            return Ok(new
            {
                clientId = paypalConfig.ClientId,
                environment = paypalConfig.Environment ?? "sandbox",
                currency = "USD"
            });
        }

        [HttpGet("GetStripePublishableKey")]
        [AllowAnonymous]
        public IActionResult GetStripePublishableKey()
        {
            var stripeConfig = _paymentOptions.Stripe;
            if (stripeConfig == null || string.IsNullOrEmpty(stripeConfig.PublishableKey))
                return BadRequest(new { error = "Stripe is not configured" });

            return Ok(new { publishableKey = stripeConfig.PublishableKey });
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        /// <summary>
        /// Returns the shipment only if the caller owns it (or is Admin). Same answer for
        /// "missing" and "not yours" so nobody can probe for valid shipment IDs.
        /// </summary>
        private async Task<ShippmentDto?> LoadOwnedShipmentAsync(Guid shipmentId)
        {
            if (shipmentId == Guid.Empty) return null;

            var shipment = await _shipmentQuery.GetByIdAsync(shipmentId);
            if (shipment == null) return null;

            var userId = _currentUser.GetLoggedInUser();
            if (!User.IsOwnerOrAdmin(shipment, userId))
            {
                _logger.LogWarning("User {UserId} tried to pay for shipment {ShipmentId} that belongs to someone else", userId, shipmentId);
                return null;
            }
            return shipment;
        }

        /// <summary>Ownership + "not already paid" + "amount matches the server price".</summary>
        /// 
        private async Task<(ShippmentDto? Shipment, IActionResult? Error)> GuardPaymentAsync(
                  Guid shipmentId, Guid? paymentMethodId, decimal clientAmount)
        {
            var shipment = await LoadOwnedShipmentAsync(shipmentId);
            if (shipment == null)
                return (null, NotFound(new { error = "Shipment not found" }));
           
      
            var payError = ShipmentPaymentRules.ValidateCanPay(shipment.IsPaid, shipment.CurrentState);
            if (payError != null)
                return (null, BadRequest(new { error = payError }));

            decimal? expected;
            try
            {
                expected = await GetExpectedAmountAsync(shipment, paymentMethodId);
            }
            catch (ArgumentException ex)
            {
                // The payment method does not exist or is inactive (CurrentState = 0).
                _logger.LogWarning(ex, "Payment method {PaymentMethodId} is not usable for shipment {ShipmentId}", paymentMethodId, shipmentId);
                return (null, BadRequest(new { error = "This payment method is not available" }));
            }
       
            if (expected == null || Math.Abs(clientAmount - expected.Value) > AmountTolerance)
            {
                _logger.LogWarning(
                    "Payment amount mismatch for shipment {ShipmentId} by user {UserId}: client sent {Sent}, server expects {Expected}",
                    shipmentId, _currentUser.GetLoggedInUser(), clientAmount, expected);
                return (null, BadRequest(new { error = "The payment amount does not match the shipment price" }));
            }
         
            return (shipment, null);
        }
   
        /// <summary>
        /// The price the server believes is correct.
        ///  - PayPal sends a payment method: expected = shipping rate + that method's commission.
        ///    CalculateTotalWithCommission throws ArgumentException if the method is missing or inactive.
        ///  - Stripe sends no payment method and never adds commission (the capture stores commission 0),
        ///    so expected = the shipping rate. We deliberately do NOT use shipment.PaymentMethodId here:
        ///    it can hold the seeded "Stripe" method, which is inactive (CurrentState = 0).
        /// </summary>
        private async Task<decimal?> GetExpectedAmountAsync(ShippmentDto shipment, Guid? paymentMethodId)
        {
            var rate = shipment.ShippingRate ?? 0m;
            if (rate <= 0) return null;

            if (paymentMethodId == null || paymentMethodId == Guid.Empty)
                return rate;

            return await _paymentMethods.CalculateTotalWithCommission(paymentMethodId.Value, rate);
        }

        /// <summary>Send a SignalR message to the shipment owner and to staff only.</summary>
        private async Task NotifyAsync(Guid? ownerId, object payload)
        {
            var groups = new List<string> { HubGroups.Staff };
            if (ownerId.HasValue) groups.Add(HubGroups.ForUser(ownerId.Value));

            await _hubContext.Clients.Groups(groups).SendAsync("ShipmentStatusUpdated", payload);
        }

        /// <summary>
        /// Turns a failed service result into an HTTP response.
        /// 4xx: the message is meant for the caller. 5xx: details stay in the log only.
        /// </summary>
        private IActionResult MapFailure(PaymentOrchestrationResult result, string operation)
        {
            var code = result.StatusCode is >= 400 and < 600 ? result.StatusCode : 500;

            if (code >= 500)
            {
                _logger.LogError("{Operation} failed: {Error}. Details: {Details}", operation, result.Error, result.Details);
                return StatusCode(500, new { error = result.Error });
            }
            return code switch
            {
                404 => NotFound(new { error = result.Error }),
                400 => BadRequest(new { error = result.Error, status = result.Status }),
                _ => StatusCode(code, new { error = result.Error })
            };
           
        }

        private ObjectResult Generic500(string message) => StatusCode(500, new { error = message });
    }
}



















