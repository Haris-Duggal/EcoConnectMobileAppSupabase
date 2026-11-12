using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Feed
{
    public class PostRequestModel
    {
        public string Content { get; set; } = string.Empty;
        public string? ImageUrl { get; set; }
    }
}
