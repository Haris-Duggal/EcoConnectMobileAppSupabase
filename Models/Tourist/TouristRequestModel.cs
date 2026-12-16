using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Tourist
{
    public class TouristRequestModel
    {
        [Required(ErrorMessage = "Full name is required.")]
        [StringLength(100, MinimumLength = 2, ErrorMessage = "Full name must be between 2 and 100 characters.")]
        [RegularExpression(@".*\S.*", ErrorMessage = "Full name cannot be blank.")]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Username is required.")]
        [StringLength(30, MinimumLength = 3, ErrorMessage = "Username must be between 3 and 30 characters.")]
        [RegularExpression(@"^(?!\.)(?!.*\.\.)[a-z0-9._]{3,30}(?<!\.)$", ErrorMessage = "Use 3–30 lowercase letters, numbers, periods, or underscores (no leading, trailing, or double periods).")]
        public string Username { get; set; } = string.Empty;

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
