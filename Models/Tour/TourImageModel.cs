using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Tour
{
    public class TourImageModel
    {
        public string ImageUrl { get; set; } = string.Empty;
        public bool IsThumbnail { get; set; }
    }
}
