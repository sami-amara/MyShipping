
using Business.Contracts;
using Business.DTOS;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApi.Models;

namespace WebApi.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class ShippingTypesController : ControllerBase
    {
        private readonly IShippingTypes _shippingTypes;

        public ShippingTypesController(IShippingTypes shippingTypes)
        {
            _shippingTypes = shippingTypes;
        }

        [HttpGet]
        public async Task<ActionResult<ApiResponse<List<ShippingTypeDto>>>> Get()
        {
            var types = await _shippingTypes.GetAll();
            return Ok(ApiResponse<List<ShippingTypeDto>>.SuccessResponse(types));
        }

        [HttpGet("{id:guid}")]
        public async Task<ActionResult<ApiResponse<ShippingTypeDto>>> GetById(Guid id)
        {
            var type = await _shippingTypes.GetById(id);
            if (type == null)
            {
                return NotFound(ApiResponse<ShippingTypeDto>.FailureResponse(
                    "Shipping type not found", new List<Error> { new Error("E003", "Shipping type not found") }));
            }

            return Ok(ApiResponse<ShippingTypeDto>.SuccessResponse(type));
        }
    }
}






















