using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Agency
{
    public class AgencyResponseModel
    {
        public string AgencyId { get; set; } = string.Empty;
        public string GoogleUserId { get; set; } = string.Empty;
        public string AgencyName { get; set; } = string.Empty;
        public int CityId { get; set; }
        public string CityName { get; set; } = string.Empty;
        public string ProvinceName { get; set; } = string.Empty;
        public string CompleteAddress { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string? LogoUrl { get; set; }
        public string? CoverUrl { get; set; }
        public bool IsVerified { get; set; }
        public DateTime? CreatedAt { get; set; }
    }
}
