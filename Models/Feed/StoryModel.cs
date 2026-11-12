using System;

namespace Models.Feed
{
    public class StoryModel
    {
        public long StoryId { get; set; }
        public string AgencyId { get; set; } = string.Empty;
        public string AgencyName { get; set; } = string.Empty;
        public string? LogoUrl { get; set; }
        public string AgencyLogoUrl
        {
            get => LogoUrl ?? string.Empty;
            set => LogoUrl = value;
        }
        public string MediaUrl { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime ExpiresAt { get; set; }
        public bool IsVerified { get; set; }
        public DateTime UtcExpiresAt => ExpiresAt.Kind == DateTimeKind.Utc 
            ? ExpiresAt 
            : DateTime.SpecifyKind(ExpiresAt, DateTimeKind.Utc);

        public bool IsArchived => UtcExpiresAt <= DateTime.UtcNow;
    }
}
