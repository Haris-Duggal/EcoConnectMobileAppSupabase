using System;

namespace Models.Booking
{
    public class TripWallMediaModel
    {
        public long MediaId { get; set; }
        public int ScheduleId { get; set; }
        public string GoogleUserId { get; set; } = string.Empty;
        public string ImageUrl { get; set; } = string.Empty;
        public string? Caption { get; set; }
        public bool IsApproved { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
