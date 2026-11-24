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
        public int MaxParticipants { get; set; }
        public int Days { get; set; }
        public int Nights { get; set; }
        public string OriginCityName { get; set; } = string.Empty;
        public string DestinationCityName { get; set; } = string.Empty;
        public string TripCode { get; set; } = string.Empty;

        public string GuideInitials 
        { 
            get 
            {
                if (string.IsNullOrWhiteSpace(AgencyName)) return "AG";
                return AgencyName.Length >= 2 ? AgencyName.Substring(0, 2).ToUpper() : AgencyName.ToUpper();
            }
        }

        public int EffectiveDays => Days > 0 ? Days : Math.Max(1, (EndDate.Date - StartDate.Date).Days);

        public int EffectiveNights => Days > 0 ? Math.Max(0, Nights) : Math.Max(0, EffectiveDays - 1);

        public string Duration => FormatDuration(EffectiveDays, EffectiveNights);

        public string RouteDisplay => FormatRoute(OriginCityName, DestinationCityName);

        public string DateRangeDisplay
        {
            get
            {
                if (StartDate == default) return "Dates to be announced";
                var computedEnd = EndDate > StartDate ? EndDate : StartDate.AddDays(Math.Max(0, EffectiveDays - 1));
                if (computedEnd.Date <= StartDate.Date)
                    return StartDate.ToString("MMM dd, yyyy");

                return StartDate.Year == computedEnd.Year
                    ? $"{StartDate:MMM dd} – {computedEnd:MMM dd, yyyy}"
                    : $"{StartDate:MMM dd, yyyy} – {computedEnd:MMM dd, yyyy}";
            }
        }

        /// <summary>
        /// Formats tour duration into plain, non-technical English (e.g. "3 Days, 2 Nights" or "1 Day Trip").
        /// </summary>
        public static string FormatDuration(int days, int nights)
        {
            var safeDays = Math.Max(1, days);
            var safeNights = Math.Max(0, nights);

            if (safeDays == 1 && safeNights == 0)
                return "1 Day Trip";

            var dayLabel = safeDays == 1 ? "1 Day" : $"{safeDays} Days";
            var nightLabel = safeNights == 1 ? "1 Night" : $"{safeNights} Nights";
            return $"{dayLabel}, {nightLabel}";
        }

        /// <summary>
        /// Formats an origin-to-destination route label cleanly.
        /// </summary>
        public static string FormatRoute(string? origin, string? destination, string fallback = "")
        {
            var hasOrigin = !string.IsNullOrWhiteSpace(origin);
            var hasDest = !string.IsNullOrWhiteSpace(destination);

            if (hasOrigin && hasDest)
                return $"{origin!.Trim()} → {destination!.Trim()}";
            if (hasDest)
                return destination!.Trim();
            if (hasOrigin)
                return origin!.Trim();
            return fallback;
        }
    }
}
