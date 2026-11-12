using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

using System.Text.Json.Serialization;

namespace Models.Feed
{
    public class PostModel
    {
        public long PostId { get; set; }
        public string AgencyId { get; set; } = string.Empty;
        public string AgencyName { get; set; } = string.Empty;
        
        [JsonPropertyName("logoUrl")]
        public string AgencyLogoUrl { get; set; } = string.Empty;
        
        public string Location { get; set; } = string.Empty;
        public string ImageUrl { get; set; } = string.Empty;
        
        [JsonPropertyName("content")]
        public string Caption { get; set; } = string.Empty;
        
        [JsonPropertyName("likeCount")]
        public int LikesCount { get; set; }
        
        [JsonPropertyName("commentCount")]
        public int CommentsCount { get; set; }
        
        public bool IsLikedByMe { get; set; }
        public DateTime CreatedAt { get; set; }
        
        [JsonPropertyName("comments")]
        public List<CommentModel> RecentComments { get; set; } = new();
    }
}
