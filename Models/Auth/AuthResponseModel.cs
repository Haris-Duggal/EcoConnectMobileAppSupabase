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
        public bool HasAgency { get; set; }
        public string? AgencyId { get; set; }
    }
}
