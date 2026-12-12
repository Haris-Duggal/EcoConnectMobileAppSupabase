namespace Models
{
    public class OfflineOutboxSummaryModel
    {
        public int PendingChatMessages { get; set; }
        public int PendingPhotos { get; set; }
        public int PendingCheckIns { get; set; }
        public int TotalPending => PendingChatMessages + PendingPhotos + PendingCheckIns;

        public int FlushedChatMessages { get; set; }
        public int FlushedPhotos { get; set; }
        public int FlushedCheckIns { get; set; }
        public int TotalFlushed => FlushedChatMessages + FlushedPhotos + FlushedCheckIns;
    }
}
