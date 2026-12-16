
using Business.Constants;
using Business.Contracts;
using Business.Contracts.Exceptions;
using Business.Contracts.Payments;
using Business.Contracts.Shipment;
using Business.DTOS;
using DataAccessLayer.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApi.Models;
using WebApi.Security;

namespace WebApi.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class PaymentTransactionsController : ControllerBase
    {
        private const int MaxPageSize = 50;

        private readonly IPaymentTransactionService _paymentTransactionService;
        private readonly IShipmentQuery _shipmentQuery;
        private readonly IPaymentMethods _paymentMethods;
        private readonly ICurrentUser _currentUser;
        private readonly ILogger<PaymentTransactionsController> _logger;

        public PaymentTransactionsController(
            IPaymentTransactionService paymentTransactionService,
            IShipmentQuery shipmentQuery,
            IPaymentMethods paymentMethods,
            ICurrentUser currentUser,
            ILogger<PaymentTransactionsController> logger)
        {
            _paymentTransactionService = paymentTransactionService;
            _shipmentQuery = shipmentQuery;
            _paymentMethods = paymentMethods;
            _currentUser = currentUser;
            _logger = logger;
        }

        /// <summary>
        /// POST /api/PaymentTransactions/process
        /// The price is read from the shipment on the server. The client's ShippingRate is ignored.
        /// </summary>
        [HttpPost("process")]
        public async Task<ActionResult<ApiResponse<PaymentTransactionDto>>> ProcessPayment([FromBody] ProcessPaymentRequest request)
        {
            try
            {
                if (request.ShipmentId == Guid.Empty)
                    return BadRequest(Fail("E001", "Shipment ID is required"));

                if (request.PaymentMethodId == Guid.Empty)
                    return BadRequest(Fail("E002", "Payment method ID is required"));

                var shipment = await _shipmentQuery.GetByIdAsync(request.ShipmentId);
                if (shipment == null || !User.IsOwnerOrAdmin(shipment, _currentUser.GetLoggedInUser()))
                    return NotFound(Fail("E008", "Shipment not found"));

                if (shipment.IsPaid)
                    return BadRequest(Fail("E015", "This shipment is already paid"));

                var serverRate = shipment.ShippingRate ?? 0m;
                if (serverRate <= 0)
                    return BadRequest(Fail("E003", "This shipment has no valid shipping rate"));

                var transaction = await _paymentTransactionService.ProcessPayment(
                    request.ShipmentId,
                    request.PaymentMethodId,
                    serverRate,
                    request.PaymentMethodToken);

                if (transaction.TransactionStatus == 2) // Failed
                {
                    _logger.LogWarning("Payment failed for shipment {ShipmentId}: {Error}", request.ShipmentId, transaction.ErrorMessage);
                    return BadRequest(Fail("E004", transaction.ErrorMessage ?? "Payment processing failed"));
                }

                _logger.LogInformation("Payment processed for shipment {ShipmentId}. Reference: {Reference}",
                    request.ShipmentId, transaction.TransactionReference);

                return Ok(ApiResponse<PaymentTransactionDto>.SuccessResponse(transaction));
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning(ex, "Invalid payment request");
                return BadRequest(Fail("E005", "Invalid payment request"));
            }
            catch (DataAccessExceptions ex)
            {
                _logger.LogError(ex, "Database error processing payment");
                return StatusCode(500, Fail("E006", "Database error occurred"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing payment");
                return StatusCode(500, Fail("E007", "An unexpected error occurred"));
            }
        }

        /// <summary>GET /api/PaymentTransactions/shipment/{shipmentId} (owner or staff)</summary>
        [HttpGet("shipment/{shipmentId:guid}")]
        public async Task<ActionResult<ApiResponse<PaymentTransactionDto>>> GetByShipmentId(Guid shipmentId)
        {
            try
            {
                var shipment = await _shipmentQuery.GetByIdAsync(shipmentId);
                if (shipment == null || !User.CanView(shipment, _currentUser.GetLoggedInUser()))
                    return NotFound(Fail("E008", "Transaction not found"));

                var transaction = await _paymentTransactionService.GetByShipmentId(shipmentId);
                if (transaction == null)
                    return NotFound(Fail("E008", "Transaction not found"));

                return Ok(ApiResponse<PaymentTransactionDto>.SuccessResponse(transaction));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving payment transaction for shipment {ShipmentId}", shipmentId);
                return StatusCode(500, Fail("E009", "An error occurred"));
            }
        }

        /// <summary>GET /api/PaymentTransactions/my-history?page=1&amp;pageSize=10 (the caller's own payments)</summary>
        [HttpGet("my-history")]
        public async Task<ActionResult<ApiResponse<DataAccessLayer.Model.PagedResult<PaymentTransactionDto>>>> GetMyHistory(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 10)
        {
            try
            {
                page = Math.Max(1, page);
                pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

                var userId = _currentUser.GetLoggedInUser();
                var paged = await _paymentTransactionService.GetUserPaymentHistory(page, pageSize, userId);

                return Ok(ApiResponse<DataAccessLayer.Model.PagedResult<PaymentTransactionDto>>.SuccessResponse(paged));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving payment history");
                var error = new Error("E010", "An error occurred");
                return StatusCode(500, ApiResponse<DataAccessLayer.Model.PagedResult<PaymentTransactionDto>>
                    .FailureResponse("An error occurred", new List<Error> { error }));
            }
        }

        /// <summary>
        /// POST /api/PaymentTransactions/{transactionId}/refund
        /// Admin only. Note: this refunds the money but does NOT change the shipment status.
        /// The full flow (money + status) is POST /api/Payment/Refund.
        /// </summary>
        [HttpPost("{transactionId:guid}/refund")]
        [Authorize(Roles = $"{RoleNames.Admin}")]
        public async Task<ActionResult<ApiResponse<PaymentTransactionDto>>> SimulateRefund(
            Guid transactionId,
            [FromBody] RefundRequest request)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(request.Reason))
                    return BadRequest(Fail("E011", "Refund reason is required"));

                var original = await _paymentTransactionService.GetByIdAsync(transactionId);
                if (original == null)
                    return NotFound(Fail("E012", "Payment transaction not found"));

                var transaction = await _paymentTransactionService.RefundPayment(original.ShipmentId, request.Reason);
                _logger.LogInformation("Refund processed for transaction {TransactionId}", transactionId);

                return Ok(ApiResponse<PaymentTransactionDto>.SuccessResponse(transaction));
            }
            catch (ArgumentException)
            {
                return BadRequest(Fail("E012", "Shipment not found"));
            }
            catch (BusinessRuleException ex)
            {
                return BadRequest(Fail("E013", ex.Message));
            }
        
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing refund for transaction {TransactionId}", transactionId);
                return StatusCode(500, Fail("E014", "An error occurred"));
            }
        }

        private static ApiResponse<PaymentTransactionDto> Fail(string code, string message) =>
            ApiResponse<PaymentTransactionDto>.FailureResponse(message, new List<Error> { new Error(code, message) });
    }

    public class ProcessPaymentRequest
    {
        public Guid ShipmentId { get; set; }
        public Guid PaymentMethodId { get; set; }

        /// <summary>Ignored by the server. The price is read from the shipment.</summary>
        public decimal ShippingRate { get; set; }
        public string? PaymentMethodToken { get; set; }
    }

    public class RefundRequest
    {
        public string Reason { get; set; } = string.Empty;
    }
}


















