using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Agency
{
    public class AgencyRequestModel
    {
        public string AgencyName { get; set; } = string.Empty;
        public int CityId { get; set; }
        public string CompleteAddress { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string? LogoUrl { get; set; }
        public string? CoverUrl { get; set; }
    }
}
