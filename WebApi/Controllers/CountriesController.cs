using Business.Contracts;
using Business.DTOS;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApi.Models;

namespace WebApi.Controllers
{
    /// <summary>Reference data. Any logged-in user may read it.</summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class CountriesController : ControllerBase
    {
        private readonly ICountry _country;

        public CountriesController(ICountry country)
        {
            _country = country;
        }

        [HttpGet]
        public async Task<ActionResult<ApiResponse<List<CountryDto>>>> Get()
        {
            var countries = await _country.GetAll();
            return Ok(ApiResponse<List<CountryDto>>.SuccessResponse(countries));
        }

        [HttpGet("{id:guid}")]
        public async Task<ActionResult<ApiResponse<CountryDto>>> GetById(Guid id)
        {
            var country = await _country.GetById(id);
            if (country == null)
            {
                return NotFound(ApiResponse<CountryDto>.FailureResponse(
                    "Country not found", new List<Error> { new Error("E003", "Country not found") }));
            }

            return Ok(ApiResponse<CountryDto>.SuccessResponse(country));
        }
    }
}





















