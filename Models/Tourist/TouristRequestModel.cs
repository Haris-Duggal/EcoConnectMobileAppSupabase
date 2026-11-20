using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Tourist
{
    public class TouristRequestModel
    {
        [StringLength(100, ErrorMessage = "Full name cannot exceed 100 characters.")]
        public string? FullName { get; set; }

        [Required(ErrorMessage = "Phone number is required.")]
        [RegularExpression(@"^(\+92|0)?3\d{2}-?\d{7}$", ErrorMessage = "Enter a valid mobile number (e.g. 0300-1234567 or 03001234567).")]
        public string PhoneNumber { get; set; } = string.Empty;

        [RegularExpression(@"^(\d{5}-?\d{7}-?\d{1})?$", ErrorMessage = "CNIC must be 13 digits (e.g. 12345-1234567-1).")]
        public string CNIC { get; set; } = string.Empty;

        [Range(1, int.MaxValue, ErrorMessage = "Please select a valid city.")]
        public int CityId { get; set; }

        [Required(ErrorMessage = "Complete address is required.")]
        [StringLength(200, MinimumLength = 5, ErrorMessage = "Address must be between 5 and 200 characters.")]
        public string CompleteAddress { get; set; } = string.Empty;

        [StringLength(300, ErrorMessage = "Bio cannot exceed 300 characters.")]
        public string? Bio { get; set; }

        public string? ProfileImageUrl { get; set; }
        public string? CoverUrl { get; set; }
    }
}
