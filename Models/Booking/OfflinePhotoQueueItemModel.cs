using System;

namespace Models.Booking
{
    public class OfflinePhotoQueueItemModel
    {
        public long QueueId { get; set; }
        public string UserId { get; set; } = string.Empty;
        public int ScheduleId { get; set; }
        public string? TripTitle { get; set; }
        public string LocalFilePath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string ContentType { get; set; } = "image/jpeg";
        public string? Caption { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public string SyncStatus { get; set; } = "Pending";
        public string? LastError { get; set; }
        public string? PreviewDataUri { get; set; }
    }
}
