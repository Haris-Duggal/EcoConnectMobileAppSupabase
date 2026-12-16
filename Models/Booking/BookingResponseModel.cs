using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Booking
{
    public class BookingResponseModel
    {
        public long BookingId { get; set; }
        public decimal TotalAmount { get; set; }
        public string Status { get; set; } = string.Empty;
        public string PaymentStatus { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }

        public int? ScheduleId { get; set; }
        public DateTime? StartDate { get; set; }
        public TimeSpan? StartTime { get; set; }
        public string? PackageId { get; set; }
        public string? Title { get; set; }
        public string? CoverImage { get; set; }
        public int? Days { get; set; }
        public int? Nights { get; set; }
        public string? AgencyName { get; set; }
        public string? TripCode { get; set; }
        public string? AgencyPhone { get; set; }
        public string? AgencyLogoUrl { get; set; }
        public bool IsAgencyVerified { get; set; }
        public bool IsCachedOffline { get; set; }
        public DateTime? LastSyncedAtUtc { get; set; }
        public bool IsCheckedIn { get; set; }
        public DateTime? CheckedInAtUtc { get; set; }
        public bool IsCheckInPendingSync { get; set; }
        public List<string> SelectedAddons { get; set; } = new();

        public string FormattedDuration =>
            Days.HasValue && Days.Value > 0
                ? Models.Tour.TourPackageModel.FormatDuration(Days.Value, Nights ?? Math.Max(0, Days.Value - 1))
                : string.Empty;

        public string? TouristId { get; set; }
        public string? TouristUsername { get; set; }
        public string? FullName { get; set; }
        public string? EmailAddress { get; set; }
        public string? PhoneNumber { get; set; }

        public string FormattedUsername => string.IsNullOrWhiteSpace(TouristUsername) ? string.Empty : $"@{TouristUsername.TrimStart('@')}";
    }
}
