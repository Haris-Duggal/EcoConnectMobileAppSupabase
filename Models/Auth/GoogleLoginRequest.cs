using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Auth
{
    public class GoogleLoginRequest
    {
        public string IdToken { get; set; } = string.Empty;
    }
}
