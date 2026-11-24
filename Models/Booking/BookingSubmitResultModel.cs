namespace Models.Booking
{
    public class BookingSubmitResultModel
    {
        public bool Success { get; set; }
        public bool AutoApproved { get; set; }
        public long? ConversationId { get; set; }
        public string Status { get; set; } = "Pending";
        public string? ErrorMessage { get; set; }
    }
}
