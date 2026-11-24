namespace Models.Tour
{
    public class TripCodeLookupResultModel
    {
        public bool Found { get; set; }
        public bool CanOpen { get; set; }
        public string StatusReason { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public int? ScheduleId { get; set; }
        public string? TripCode { get; set; }
        public bool IsPrivate { get; set; }
        public bool AutoApproveWithCode { get; set; }
        public int AvailableSeats { get; set; }
        public string? Title { get; set; }
    }
}
