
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
    public class ShippingPackagController : ControllerBase
    {
        private readonly IShippingPackage _shippingPackage;

        public ShippingPackagController(IShippingPackage shippingPackage)
        {
            _shippingPackage = shippingPackage;
        }

        [HttpGet]
        public async Task<ActionResult<ApiResponse<List<ShipingPackgingDto>>>> Get()
        {
            var packages = await _shippingPackage.GetAll();
            return Ok(ApiResponse<List<ShipingPackgingDto>>.SuccessResponse(packages));
        }

        [HttpGet("{id:guid}")]
        public async Task<ActionResult<ApiResponse<ShipingPackgingDto>>> GetById(Guid id)
        {
            var package = await _shippingPackage.GetById(id);
            if (package == null)
            {
                return NotFound(ApiResponse<ShipingPackgingDto>.FailureResponse(
                    "Shipping package not found", new List<Error> { new Error("E003", "Shipping package not found") }));
            }

            return Ok(ApiResponse<ShipingPackgingDto>.SuccessResponse(package));
        }
    }
}






















