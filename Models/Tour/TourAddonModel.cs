using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Tour
{
    public class TourAddonModel
    {
        public int PackageAddonId { get; set; }
        public int AddonId { get; set; }
        public string AddonName { get; set; } = string.Empty;
        public decimal Price { get; set; }
    }
}
