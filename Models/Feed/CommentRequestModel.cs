using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Feed
{
    public class CommentRequestModel
    {
        public string Content { get; set; } = string.Empty;

        public string Text
        {
            get => Content;
            set => Content = value;
        }
    }
}
