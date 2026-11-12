using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Package
{
    public class PackageResponseModel
    {
        public string PackageId { get; set; } = string.Empty;
        public string AgencyId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string OriginCityName { get; set; } = string.Empty;
        public string DestinationCityName { get; set; } = string.Empty;
        public int Days { get; set; }
        public int Nights { get; set; }
        public int Stops { get; set; }
        public double BasePrice { get; set; }
        public bool IsActive { get; set; }
        public string? ThumbnailUrl { get; set; }
    }
}
