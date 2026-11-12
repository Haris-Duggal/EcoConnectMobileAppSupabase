using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Tour
{
    public class TourDetailsModel
    {
        public int ScheduleId { get; set; }
        public string PackageId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string CoverImage { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public TimeSpan StartTime { get; set; }
        public DateTime EndDate { get; set; }
        public decimal Price { get; set; }
        public string AgencyName { get; set; } = string.Empty;
        public string AgencyLogo { get; set; } = string.Empty;
        public int TotalSeats { get; set; }
        public int AvailableSeats { get; set; }
        public int Days { get; set; }
        public int Nights { get; set; }
        public decimal AverageRating { get; set; }

        public List<TourItineraryModel> Itinerary { get; set; } = new();
        public List<string> Services { get; set; } = new();
        public List<TourAddonModel> Addons { get; set; } = new();
        public List<TourImageModel> Images { get; set; } = new();
        
        public string Duration
        {
            get
            {
                if (Days > 0)
                {
                    return $"{Days}D / {Nights}N";
                }
                var days = (EndDate - StartDate).Days;
                if (days <= 0) days = 1;
                return $"{days}D / {Math.Max(1, days - 1)}N";
            }
        }
    }
}
