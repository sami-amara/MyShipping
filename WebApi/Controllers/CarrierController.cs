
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
    public class CarrierController : ControllerBase
    {
        private readonly ICarrier _carrier;

        public CarrierController(ICarrier carrier)
        {
            _carrier = carrier;
        }

        [HttpGet]
        public async Task<ActionResult<ApiResponse<List<CarrierDto>>>> Get()
        {
            var carriers = await _carrier.GetAll();
            return Ok(ApiResponse<List<CarrierDto>>.SuccessResponse(carriers));
        }

        [HttpGet("{id:guid}")]
        public async Task<ActionResult<ApiResponse<CarrierDto>>> GetById(Guid id)
        {
            var carrier = await _carrier.GetById(id);
            if (carrier == null)
            {
                return NotFound(ApiResponse<CarrierDto>.FailureResponse(
                    "Carrier not found", new List<Error> { new Error("E003", "Carrier not found") }));
            }

            return Ok(ApiResponse<CarrierDto>.SuccessResponse(carrier));
        }
    }
}


















