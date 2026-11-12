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
        
        public string? FullName { get; set; }
        public string? EmailAddress { get; set; }
        public string? PhoneNumber { get; set; }
    }
}
