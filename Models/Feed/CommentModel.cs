using System;
using System.Text.Json.Serialization;

namespace Models.Feed
{
    public class CommentModel
    {
        public long CommentId { get; set; }

        [JsonPropertyName("fullName")]
        public string UserName { get; set; } = string.Empty;

        [JsonPropertyName("content")]
        public string Text { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; }

        [JsonPropertyName("profileImageUrl")]
        public string? ProfileImageUrl { get; set; }
    }
}
