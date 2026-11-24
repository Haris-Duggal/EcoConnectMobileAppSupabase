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
        public int ReviewsCount { get; set; }
        public string OriginCityName { get; set; } = string.Empty;
        public string DestinationCityName { get; set; } = string.Empty;
        public string? SpecialNotes { get; set; }
        public bool IsAgencyVerified { get; set; } = true;
        public string Difficulty { get; set; } = "Moderate";
        public string TripCode { get; set; } = string.Empty;
        public bool IsPrivate { get; set; }
        public bool AutoApproveWithCode { get; set; }

        public List<TourItineraryModel> Itinerary { get; set; } = new();
        public List<string> Services { get; set; } = new();
        public List<TourAddonModel> Addons { get; set; } = new();
        public List<TourImageModel> Images { get; set; } = new();

        public string RouteDisplay =>
            TourPackageModel.FormatRoute(OriginCityName, DestinationCityName, "Northern Areas, Pakistan");

        public string Duration
        {
            get
            {
                if (Days > 0)
                    return TourPackageModel.FormatDuration(Days, Nights);

                var days = Math.Max(1, (EndDate.Date - StartDate.Date).Days);
                return TourPackageModel.FormatDuration(days, Math.Max(0, days - 1));
            }
        }
    }
}
