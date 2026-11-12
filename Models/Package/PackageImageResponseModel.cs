using System;

namespace Models.Package
{
    public class PackageImageResponseModel
    {
        public int ImageId { get; set; }
        public string PackageId { get; set; } = string.Empty;
        public string ImageUrl { get; set; } = string.Empty;
        public bool IsThumbnail { get; set; }
        public int DisplayOrder { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
