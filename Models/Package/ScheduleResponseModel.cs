using System;

namespace Models.Package
{
    public class ScheduleResponseModel
    {
        public int ScheduleId { get; set; }
        public string AgencyId { get; set; } = string.Empty;
        public string PackageId { get; set; } = string.Empty;

        // Joined Data for the UI Card
        public string PackageTitle { get; set; } = string.Empty;
        public string OriginCityName { get; set; } = string.Empty;
        public string DestinationCityName { get; set; } = string.Empty;
        public int Days { get; set; }
        public decimal BasePrice { get; set; }

        public DateTime StartDate { get; set; }
        public TimeSpan StartTime { get; set; }
        public int MaxParticipants { get; set; }
        public int BookedSeats { get; set; }
        public int AvailableSeats => Math.Max(0, MaxParticipants - BookedSeats);
        public string? SpecialNotes { get; set; }
        public string TripCode { get; set; } = string.Empty;
        public bool IsPrivate { get; set; }
        public bool AutoApproveWithCode { get; set; }

        public bool IsCancelled { get; set; }
        public DateTime? CompletedAt { get; set; }
        public string CalculatedStatus { get; set; } = string.Empty; // e.g. "Upcoming", "Completed"
        public DateTime CreatedAt { get; set; }
    }
}
