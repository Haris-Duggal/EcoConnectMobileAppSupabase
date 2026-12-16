using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Auth
{
    public class AuthResponseModel
    {
        public string GoogleUserId { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string EmailAddress { get; set; } = string.Empty;
        public int RoleId { get; set; }
        public string RoleName { get; set; } = string.Empty;
        public bool HasTourist { get; set; }
        public string? TouristId { get; set; }
        public string? TouristFullName { get; set; }
        public string? TouristUsername { get; set; }
        public string? TouristAvatarUrl { get; set; }
        public bool HasAgency { get; set; }
        public string? AgencyId { get; set; }
        public string? AgencyName { get; set; }
        public string? AgencyLogoUrl { get; set; }
    }
}
