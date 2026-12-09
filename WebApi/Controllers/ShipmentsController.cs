using Business.Constants;
using Business.Contracts;
using Business.Contracts.Exceptions;
using Business.Contracts.Shipment;
using Business.DTOS;
using Business.Services.Shipment.ManageShipmentsState;
using DataAccessLayer.Exceptions;
using DataAccessLayer.Model;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WebApi.Models;
using WebApi.Security;

namespace WebApi.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class ShipmentsController : ControllerBase
    {
        private const int MaxPageSize = 50;
        private const int MaxReasonLength = 500;

        private readonly ILogger<ShipmentsController> _logger;
        private readonly IShipmentQuery _shipmentQuery;
        private readonly IShipmentStateHandlerFactory _shipmentStateHandlerFactory;
        private readonly ICurrentUser _currentUser;

        public ShipmentsController(
            ILogger<ShipmentsController> logger,
            IShipmentQuery shipmentQuery,
            IShipmentStateHandlerFactory shipmentStateHandlerFactory,
            ICurrentUser currentUser)
        {
            _logger = logger;
            _shipmentQuery = shipmentQuery;
            _shipmentStateHandlerFactory = shipmentStateHandlerFactory;
            _currentUser = currentUser;
        }

        // ------------------------------------------------------------------
        // READ endpoints: a customer sees only their own shipments, staff see all.
        // ------------------------------------------------------------------

        [HttpGet("paged")]
        public async Task<ActionResult> GetPaged([FromQuery] int page = 1, [FromQuery] int pageSize = 10)
        {
            // Never trust paging values from the client: pageSize=1000000 would load the whole table.
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

            try
            {
                var paged = await _shipmentQuery.GetShipments(
                    pageNumber: page,
                    pageSize: pageSize,
                    isUserData: !User.IsStaff(),   // true = only the logged-in user's shipments
                    statuses: null);

                return Ok(new
                {
                    Items = paged?.Items ?? new List<ShippmentDto>(),
                    Page = paged?.Page ?? page,
                    PageSize = paged?.PageSize ?? pageSize,
                    TotalCount = paged?.TotalCount ?? 0,
                    TotalPages = paged?.TotalPages ?? 0
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "GetPaged failed");
                return StatusCode(500, "Failed to get paged shipments");
            }
        }

        // Legacy non-paged list. Prefer /paged. Kept so existing callers keep working.
        [HttpGet]
        public async Task<ActionResult<ApiResponse<List<ShippmentDto>>>> Get()
        {
            try
            {
                List<ShippmentDto> shipments;
                if (User.IsStaff())
                {
                    shipments = await _shipmentQuery.GetShipments() ?? new List<ShippmentDto>();
                }
                else
                {
                    var paged = await _shipmentQuery.GetShipments(1, MaxPageSize, isUserData: true, statuses: null);
                    shipments = paged?.Items?.ToList() ?? new List<ShippmentDto>();
                }

                // An empty list is a valid answer, not a failure.
                return Ok(ApiResponse<List<ShippmentDto>>.SuccessResponse(shipments));
            }
            catch (DataAccessExceptions ex)
            {
                _logger.LogError(ex, "Database error getting shipments");
                var error = new Error("E002", "Database error");
                return StatusCode(500, ApiResponse<List<ShippmentDto>>.FailureResponse("Database error", new List<Error> { error }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting shipments");
                var error = new Error("E001", "An error occurred");
                return StatusCode(500, ApiResponse<List<ShippmentDto>>.FailureResponse("An error occurred", new List<Error> { error }));
            }
        }

        [HttpGet("{id:guid}")]
        public async Task<ActionResult<ApiResponse<ShippmentDto>>> GetById(Guid id)
        {
            try
            {
                var dto = await _shipmentQuery.GetByIdAsync(id);

                // Same answer for "does not exist" and "not yours", so nobody can probe for valid IDs.
                if (dto == null || !User.CanView(dto, _currentUser.GetLoggedInUser()))
                {
                    return NotFound(ApiResponse<ShippmentDto>.FailureResponse("Shipment not found", new List<Error> { new Error("E003", "Shipment not found") }));
                }

                return Ok(ApiResponse<ShippmentDto>.SuccessResponse(dto));
            }
            catch (DataAccessExceptions ex)
            {
                _logger.LogError(ex, "Database error getting shipment with ID {Id}", id);
                var error = new Error("E002", "Database error");
                return StatusCode(500, ApiResponse<ShippmentDto>.FailureResponse("Database error", new List<Error> { error }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting shipment with ID {Id}", id);
                var error = new Error("E001", "An error occurred");
                return StatusCode(500, ApiResponse<ShippmentDto>.FailureResponse("An error occurred", new List<Error> { error }));
            }
        }

        // ------------------------------------------------------------------
        // WRITE endpoints: one endpoint per status, each with its own roles.
        // ------------------------------------------------------------------

        /// <summary>Any logged-in customer can create a shipment.</summary>
        [HttpPost("Create")]
        [EnableRateLimiting("form-submit")]
        public async Task<IActionResult> Create([FromBody] ShippmentDto shipment)
        {
            if (shipment == null)
                return BadRequest(ApiResponse<string>.FailureResponse("Shipment data is null"));

            if (!ModelState.IsValid)
            {
                var msErrors = ModelState
                    .Where(kvp => kvp.Value != null && kvp.Value.Errors.Any())
                    .ToDictionary(
                        kvp => kvp.Key,
                        kvp => kvp.Value!.Errors.Select(e => e.ErrorMessage).ToList());
                return BadRequest(new { errors = msErrors });
            }

            try
            {
                var handler = _shipmentStateHandlerFactory.GetHandler(ShipmentStatusEnum.Created);
                await handler.HandleState(shipment);
                return Ok(ApiResponse<bool>.SuccessResponse(true, "Shipment Created Successfully"));
            }
            catch (DataAccessExceptions daex)
            {
                _logger.LogError(daex, "Create database error");
                var error = new Error("E002", "Database error");
                return StatusCode(500, ApiResponse<string>.FailureResponse("Database error", new List<Error> { error }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while creating shipment");
                var error = new Error("E001", "An error occurred");
                return StatusCode(500, ApiResponse<string>.FailureResponse("An error occurred", new List<Error> { error }));
            }
        }

        [HttpPost("{id:guid}/update")]
        [EnableRateLimiting("form-submit")]
        public async Task<IActionResult> Update(Guid id, [FromBody] UpdateShipmentRequest request)
        {
            if (request == null)
                return BadRequest(ApiResponse<object>.FailureResponse("Invalid request payload"));

            if (id == Guid.Empty)
                return BadRequest(ApiResponse<object>.FailureResponse("A valid shipment ID is required"));

            try
            {
                var existing = await _shipmentQuery.GetByIdAsync(id);
                if (existing == null || !User.IsOwnerOrAdmin(existing, _currentUser.GetLoggedInUser()))
                    return NotFound(ApiResponse<object>.FailureResponse("Shipment not found"));

                // Only the editable values are copied from the request.
                var data = new ShippmentDto
                {
                    Id = id,
                    ShippingDate = request.ShippingDate,
                    ShippingTypeId = request.ShippingTypeId,
                    ShipingPackgingId = request.ShipingPackgingId,
                    Width = request.Width,
                    Height = request.Height,
                    Weight = request.Weight,
                    Length = request.Length,
                    PackageValue = request.PackageValue,
                    UserSender = new UserSenderDto
                    {
                        SenderName = request.Sender.Name,
                        Contact = request.Sender.Contact,
                        Phone = request.Sender.Phone,
                        Email = request.Sender.Email,
                        CountryId = request.Sender.CountryId,
                        CityId = request.Sender.CityId,
                        Address = request.Sender.Address,
                        OtherAddress = request.Sender.OtherAddress,
                        PostalCode = request.Sender.PostalCode,
                        IsDefault = request.Sender.IsDefault
                    },
                    UserReceiver = new UserReceiverDto
                    {
                        ReceiverName = request.Receiver.Name,
                        Contact = request.Receiver.Contact,
                        Phone = request.Receiver.Phone,
                        Email = request.Receiver.Email,
                        CountryId = request.Receiver.CountryId,
                        CityId = request.Receiver.CityId,
                        Address = request.Receiver.Address,
                        OtherAddress = request.Receiver.OtherAddress,
                        PostalCode = request.Receiver.PostalCode,
                        IsDefault = request.Receiver.IsDefault
                    }
                };

                data.CurrentState = (int)ShipmentStatusEnum.Updated;
                return await RunHandlerAsync(data, ShipmentStatusEnum.Updated, "Shipment updated successfully.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating shipment {Id}", id);
                return Failure500();
            }
        }

        [HttpPost("{id:guid}/approve")]
        [Authorize(Roles = $"{RoleNames.Admin},{RoleNames.Reviewer}")]
        [EnableRateLimiting("form-submit")]
        public Task<IActionResult> Approve(Guid id) =>
            Transition(id, ShipmentStatusEnum.Approved, "Shipment approved successfully.");

        [HttpPost("{id:guid}/ready")]
        [Authorize(Roles = $"{RoleNames.Admin},{RoleNames.Operation}")]
        [EnableRateLimiting("form-submit")]
        public Task<IActionResult> MarkReady(Guid id, [FromQuery] Guid? carrierId = null) =>
            Transition(id, ShipmentStatusEnum.ReadyForShipping, "Shipment ready for shipping.",
                dto => dto.CarrierId = carrierId ?? Guid.Empty);

        [HttpPost("{id:guid}/shipped")]
        [Authorize(Roles = $"{RoleNames.Admin},{RoleNames.OperationManager}")]
        [EnableRateLimiting("form-submit")]
        public Task<IActionResult> MarkShipped(Guid id) =>
            Transition(id, ShipmentStatusEnum.Shipped, "Shipment marked as shipped.");

        [HttpPost("{id:guid}/delivered")]
        [Authorize(Roles = $"{RoleNames.Admin},{RoleNames.OperationManager}")]
        [EnableRateLimiting("form-submit")]
        public Task<IActionResult> MarkDelivered(Guid id) =>
            Transition(id, ShipmentStatusEnum.Delivered, "Shipment marked as delivered.");

        [HttpPost("{id:guid}/cancel")]
        [Authorize(Roles = $"{RoleNames.Admin}")]
        [EnableRateLimiting("form-submit")]
        public Task<IActionResult> Cancel(Guid id, [FromBody] StatusReasonRequest? body) =>
            Transition(id, ShipmentStatusEnum.Cancelled, "Shipment cancelled.",
                dto => dto.CancellationReason = body?.Reason?.Trim(),
                reason: body?.Reason, reasonRequired: true);

        [HttpPost("{id:guid}/return")]
        [Authorize(Roles = $"{RoleNames.Admin},{RoleNames.OperationManager}")]
        [EnableRateLimiting("form-submit")]
        public Task<IActionResult> Return(Guid id, [FromBody] StatusReasonRequest? body) =>
            Transition(id, ShipmentStatusEnum.Returned, "Shipment marked as returned.",
                dto => dto.ReturnReason = body?.Reason?.Trim(),
                reason: body?.Reason, reasonRequired: true);

        [HttpPost("{id:guid}/delete")]
        [EnableRateLimiting("form-submit")]
        public Task<IActionResult> Delete(Guid id) =>
            Transition(id, ShipmentStatusEnum.Deleted, "Shipment deleted.");
       
        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        /// <summary>Validates the id and reason, builds the minimal DTO and runs the state handler.</summary>
        private async Task<IActionResult> Transition(
            Guid id,
            ShipmentStatusEnum target,
            string successMessage,
            Action<ShippmentDto>? configure = null,
            string? reason = null,
            bool reasonRequired = false)
        {
            if (id == Guid.Empty)
                return BadRequest(ApiResponse<object>.FailureResponse("Invalid shipment ID"));

            if (reasonRequired && string.IsNullOrWhiteSpace(reason))
                return BadRequest(ApiResponse<object>.FailureResponse("A reason is required"));

            if (reason != null && reason.Length > MaxReasonLength)
                return BadRequest(ApiResponse<object>.FailureResponse($"The reason must be {MaxReasonLength} characters or fewer"));

            var dto = new ShippmentDto { Id = id, CurrentState = (int)target };
            configure?.Invoke(dto);

            try
            {
                return await RunHandlerAsync(dto, target, successMessage);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to move shipment {Id} to {Target}", id, target);
                return Failure500();
            }
        }

        private async Task<IActionResult> RunHandlerAsync(ShippmentDto dto, ShipmentStatusEnum target, string successMessage)
        {
            try
            {
                var handler = _shipmentStateHandlerFactory.GetHandler(target);
                await handler.HandleState(dto);
                return Ok(ApiResponse<object>.SuccessResponse(null, successMessage));
            }
            catch (UnauthorizedAccessException)
            {
                // Not the owner. Already written to the Security Audit log by the service.
                return NotFound(ApiResponse<object>.FailureResponse("Shipment not found"));
            }
            catch (BusinessRuleException ex)
            {
                // A business rule from the handler, e.g. "must be paid before it can be approved".
                _logger.LogWarning("Business rule violation for shipment {Id} -> {Target}: {Reason}", dto.Id, target, ex.Message);
                return BadRequest(ApiResponse<object>.FailureResponse(ex.Message));
            }
          
        }

        private ObjectResult Failure500()
        {
            var error = new Error("E001", "An error occurred");
            return StatusCode(500, ApiResponse<object>.FailureResponse("An error occurred", new List<Error> { error }));
        }
    }

    /// <summary>Body for the endpoints that need a typed reason (cancel, return).</summary>
    public class StatusReasonRequest
    {
        public string? Reason { get; set; }
    }
}

















































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































































