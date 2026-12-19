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
    public class CitiesController : ControllerBase
    {
        private readonly ICity _city;

        public CitiesController(ICity city)
        {
            _city = city;
        }

        [HttpGet]
        public async Task<ActionResult<ApiResponse<List<CityDto>>>> Get()
        {
            var cities = await _city.GetAllCitites();
            return Ok(ApiResponse<List<CityDto>>.SuccessResponse(cities));
        }

        [HttpGet("{id:guid}")]
        public async Task<ActionResult<ApiResponse<CityDto>>> GetById(Guid id)
        {
            var city = await _city.GetById(id);
            if (city == null)
            {
                return NotFound(ApiResponse<CityDto>.FailureResponse(
                    "City not found", new List<Error> { new Error("E003", "City not found") }));
            }

            return Ok(ApiResponse<CityDto>.SuccessResponse(city));
        }

        // A country with no cities is a normal answer: 200 with an empty list.
        [HttpGet("GetByCountryId/{id:guid}")]
        public async Task<ActionResult<ApiResponse<List<CityDto>>>> GetByCountryId(Guid id)
        {
            var cities = await _city.GetByCountryId(id);
            return Ok(ApiResponse<List<CityDto>>.SuccessResponse(cities));
        }
    }
}







