using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Tourist
{
    public class TouristProfileModel
    {
        public string TouristId { get; set; } = string.Empty;
        public string GoogleUserId { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string EmailAddress { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string CNIC { get; set; } = string.Empty;
        public int CityId { get; set; }
        public string CityName { get; set; } = string.Empty;
        public string CompleteAddress { get; set; } = string.Empty;
        public string? Bio { get; set; }
        public string? ProfileImageUrl { get; set; }
        public string? CoverUrl { get; set; }
        public bool IsVerified { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
