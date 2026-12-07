using AppResource;
using System;
using System.ComponentModel.DataAnnotations;

namespace Business.DTOS
{
    /// <summary>
    /// Body of POST /api/Shipments/{id}/update.
    /// Contains ONLY what the owner may change. The id comes from the URL.
    /// Tracking number, carrier, payment state and audit columns are not here on purpose.
    /// </summary>
    public class UpdateShipmentRequest
    {
        [Required(ErrorMessageResourceType = typeof(ValidationMessages), ErrorMessageResourceName = "ShippingDateRequired")]
        public DateTime ShippingDate { get; set; }

        [Required(ErrorMessageResourceType = typeof(ValidationMessages), ErrorMessageResourceName = "ShippingTypeIdRequired")]
        public Guid ShippingTypeId { get; set; }

        [Required(ErrorMessageResourceType = typeof(ValidationMessages), ErrorMessageResourceName = "PackagingIdRequired")]
        public Guid ShipingPackgingId { get; set; }

        [Range(0.1, 100, ErrorMessageResourceType = typeof(ValidationMessages), ErrorMessageResourceName = "WidthInvalid")]
        public double Width { get; set; }

        [Range(0.1, 100, ErrorMessageResourceType = typeof(ValidationMessages), ErrorMessageResourceName = "HeightInvalid")]
        public double Height { get; set; }

        [Range(0.1, 100, ErrorMessageResourceType = typeof(ValidationMessages), ErrorMessageResourceName = "WeightInvalid")]
        public double Weight { get; set; }

        [Range(0.1, 100, ErrorMessageResourceType = typeof(ValidationMessages), ErrorMessageResourceName = "LengthInvalid")]
        public double Length { get; set; }

        [Range(0.01, 10000, ErrorMessageResourceType = typeof(ValidationMessages), ErrorMessageResourceName = "PackageValueInvalid")]
        public decimal PackageValue { get; set; }

        [Required]
        public UpdatePartyRequest Sender { get; set; } = null!;

        [Required]
        public UpdatePartyRequest Receiver { get; set; } = null!;
    }

    /// <summary>Contact details of the sender or the receiver. No ids: the server uses the ones stored on the shipment.</summary>
    public class UpdatePartyRequest
    {
        [Required(AllowEmptyStrings = false, ErrorMessageResourceName = "NameRequired", ErrorMessageResourceType = typeof(ValidationMessages))]
        [StringLength(200, MinimumLength = 2, ErrorMessageResourceName = "NameLength", ErrorMessageResourceType = typeof(ValidationMessages))]
        [RegularExpression(@"^[\p{L}\p{M}0-9\s\.\-']+$", ErrorMessageResourceName = "OnlyValidNamesAllowed", ErrorMessageResourceType = typeof(ValidationMessages))]
        public string Name { get; set; } = null!;

        [Required(AllowEmptyStrings = false, ErrorMessageResourceName = "ContactRequired", ErrorMessageResourceType = typeof(ValidationMessages))]
        [RegularExpression(@"^\+?[0-9\s\-]{7,15}$", ErrorMessageResourceName = "InvalidPhone", ErrorMessageResourceType = typeof(ValidationMessages))]
        public string Contact { get; set; } = null!;

        [Required(AllowEmptyStrings = false, ErrorMessageResourceName = "ContactRequired", ErrorMessageResourceType = typeof(ValidationMessages))]
        [RegularExpression(@"^\+?[0-9\s\-]{7,15}$", ErrorMessageResourceName = "InvalidPhone", ErrorMessageResourceType = typeof(ValidationMessages))]
        public string Phone { get; set; } = null!;

        [Required(AllowEmptyStrings = false, ErrorMessageResourceName = "EmailRequired", ErrorMessageResourceType = typeof(ValidationMessages))]
        [EmailAddress(ErrorMessageResourceName = "InvalidEmail", ErrorMessageResourceType = typeof(ValidationMessages))]
        public string Email { get; set; } = null!;

        public Guid CountryId { get; set; }

        [Required(ErrorMessageResourceName = "CityRequired", ErrorMessageResourceType = typeof(ValidationMessages))]
        public Guid CityId { get; set; }

        [Required(AllowEmptyStrings = false, ErrorMessageResourceName = "AddressRequired", ErrorMessageResourceType = typeof(ValidationMessages))]
        [StringLength(250, MinimumLength = 3, ErrorMessageResourceName = "AddressLength", ErrorMessageResourceType = typeof(ValidationMessages))]
        public string Address { get; set; } = null!;

        [Required(AllowEmptyStrings = false, ErrorMessageResourceName = "OtherAddressRequired", ErrorMessageResourceType = typeof(ValidationMessages))]
        [StringLength(300, MinimumLength = 3, ErrorMessageResourceName = "OtherAddressLength", ErrorMessageResourceType = typeof(ValidationMessages))]
        public string OtherAddress { get; set; } = null!;

        [Required(AllowEmptyStrings = false, ErrorMessageResourceName = "PostalRequired", ErrorMessageResourceType = typeof(ValidationMessages))]
        [RegularExpression(@"^[A-Za-z0-9\s\-]{3,10}$", ErrorMessageResourceName = "InvalidPostal", ErrorMessageResourceType = typeof(ValidationMessages))]
        public string PostalCode { get; set; } = null!;

        public bool IsDefault { get; set; }
    }
}