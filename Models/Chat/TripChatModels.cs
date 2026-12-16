using System;
using System.Collections.Generic;

namespace Models.Chat
{
    public class TripConversationModel
    {
        public long ConversationId { get; set; }
        public int ScheduleId { get; set; }
        public string GroupName { get; set; } = string.Empty;
        public string? GroupImageUrl { get; set; }
        public string AgencyId { get; set; } = string.Empty;
        public string AgencyUserId { get; set; } = string.Empty;
        public string Status { get; set; } = "Active";
        public DateTime CreatedAt { get; set; }
        public DateTime? ArchivedAt { get; set; }
        public DateTime StartDate { get; set; }
        public int? Days { get; set; }
        public string PackageId { get; set; } = string.Empty;
        public int MemberCount { get; set; }
        public bool IsAdmin { get; set; }
        public bool HasEnded { get; set; }
        public string? TripCode { get; set; }
        public bool IsPrivate { get; set; }

        public string DisplayDateRange
        {
            get
            {
                if (!Days.HasValue || Days.Value <= 1)
                    return StartDate.ToString("MMM dd, yyyy");
                var end = StartDate.AddDays(Days.Value - 1);
                return $"{StartDate:MMM dd} - {end:MMM dd, yyyy}";
            }
        }
    }

    public class TripMemberModel
    {
        public string GoogleUserId { get; set; } = string.Empty;
        public string? TouristId { get; set; }
        public string? AgencyId { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string? Username { get; set; }
        public string? ProfileImageUrl { get; set; }
        public string Role { get; set; } = "Member";
        public DateTime JoinedAt { get; set; }
        public string? EmailAddress { get; set; }
        public bool IsAdmin => string.Equals(Role, "Admin", StringComparison.OrdinalIgnoreCase);
        public string ProfileId => IsAdmin ? (!string.IsNullOrWhiteSpace(AgencyId) ? AgencyId : GoogleUserId) : (!string.IsNullOrWhiteSpace(TouristId) ? TouristId : GoogleUserId);
        public string FormattedUsername => string.IsNullOrWhiteSpace(Username) ? string.Empty : $"@{Username.TrimStart('@')}";
    }

    public class ChatMessageModel
    {
        public long LocalId { get; set; }
        public long ConversationId { get; set; }
        public string SenderUserId { get; set; } = string.Empty;
        public string SenderName { get; set; } = string.Empty;
        public string? SenderAvatar { get; set; }
        public string Content { get; set; } = string.Empty;
        public long? ReplyToId { get; set; }
        public DateTime SentAt { get; set; } = DateTime.UtcNow;
        public bool IsMe { get; set; }
        public string SyncStatus { get; set; } = "Synced";
        public bool IsPendingSync => string.Equals(SyncStatus, "Pending", StringComparison.OrdinalIgnoreCase);

        public string FormattedTime => SentAt.ToLocalTime().ToString("hh:mm tt");
    }

    public class ArchiveChatRequest
    {
        public string AdminUserId { get; set; } = string.Empty;
        public List<LocalMessageUploadDto> Messages { get; set; } = new();
    }

    public class LocalMessageUploadDto
    {
        public string SenderUserId { get; set; } = string.Empty;
        public string SenderName { get; set; } = string.Empty;
        public string? SenderAvatar { get; set; }
        public string Content { get; set; } = string.Empty;
        public long? ReplyToId { get; set; }
        public DateTime SentAt { get; set; }
    }

    public class DiscardChatRequest
    {
        public string AdminUserId { get; set; } = string.Empty;
    }

    public class TripMessageBroadcastDto
    {
        public long ConversationId { get; set; }
        public string SenderUserId { get; set; } = string.Empty;
        public string SenderName { get; set; } = string.Empty;
        public string? SenderAvatar { get; set; }
        public string Content { get; set; } = string.Empty;
        public DateTime SentAt { get; set; } = DateTime.UtcNow;
    }
}
