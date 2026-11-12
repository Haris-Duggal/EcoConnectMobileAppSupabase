using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Tour
{
    public class TourItineraryModel
    {
        public int StopId { get; set; }
        public string CityName { get; set; } = string.Empty;
        public bool IsDestination { get; set; }
        public int StopOrder { get; set; }
        public string? ViewpointName { get; set; }
        public TimeSpan? TimeFrom { get; set; }
        public TimeSpan? TimeTo { get; set; }
        public string? Details { get; set; }
    }
}
