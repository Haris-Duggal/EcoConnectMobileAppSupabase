using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Tour
{
    public class TourPackageModel
    {
        public int ScheduleId { get; set; }
        public string PackageId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public string CoverImage { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public TimeSpan StartTime { get; set; }
        public DateTime EndDate { get; set; }
        public string AgencyName { get; set; } = string.Empty;

        public double Rating { get; set; } = 4.8;
        public int ReviewsCount { get; set; } = 25;
        public string Difficulty { get; set; } = "Moderate";
        public string IncludedFeature { get; set; } = "Guided Tour";
        public string IncludedFeatureIcon { get; set; } = "landscape";
        public bool IsGuideVerified { get; set; } = true;
        public int SpotsLeft { get; set; } = 5;
        
        public string GuideInitials 
        { 
            get 
            {
                if (string.IsNullOrWhiteSpace(AgencyName)) return "AG";
                return AgencyName.Length >= 2 ? AgencyName.Substring(0, 2).ToUpper() : AgencyName.ToUpper();
            }
        }
        
        public string Duration
        {
            get
            {
                var days = (EndDate - StartDate).Days;
                if (days <= 0) days = 1;
                return $"{days}D / {Math.Max(1, days - 1)}N";
            }
        }
    }
}
