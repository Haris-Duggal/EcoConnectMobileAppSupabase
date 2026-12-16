using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Tourist
{
    public class TouristProfileModel
    {
        public string TouristId { get; set; } = string.Empty;
        public string GoogleUserId { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public DateTime? UsernameChangedAt { get; set; }
        public string EmailAddress { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string CNIC { get; set; } = string.Empty;
        public int CityId { get; set; }
        public string CityName { get; set; } = string.Empty;
        public string CompleteAddress { get; set; } = string.Empty;
        public string? Bio { get; set; }
        public string? ProfileImageUrl { get; set; }
        public string? CoverUrl { get; set; }
        public bool IsVerified { get; set; }
        public DateTime CreatedAt { get; set; }

        public string FormattedUsername => string.IsNullOrWhiteSpace(Username) ? string.Empty : $"@{Username.TrimStart('@')}";

        public DateTime? NextUsernameChangeAtUtc =>
            UsernameChangedAt.HasValue
                ? (UsernameChangedAt.Value.Kind == DateTimeKind.Utc ? UsernameChangedAt.Value : UsernameChangedAt.Value.ToUniversalTime()).AddDays(90)
                : null;

        public bool CanChangeUsername =>
            !NextUsernameChangeAtUtc.HasValue || DateTime.UtcNow >= NextUsernameChangeAtUtc.Value;

        public int DaysUntilUsernameChange =>
            NextUsernameChangeAtUtc.HasValue && NextUsernameChangeAtUtc.Value > DateTime.UtcNow
                ? Math.Max(1, (int)Math.Ceiling((NextUsernameChangeAtUtc.Value - DateTime.UtcNow).TotalDays))
                : 0;
    }

    public class UsernameAvailabilityModel
    {
        public bool IsValid { get; set; }
        public bool IsAvailable { get; set; }
        public string Normalized { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }
}
