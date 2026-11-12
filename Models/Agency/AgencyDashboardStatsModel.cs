using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Agency
{
    public class AgencyDashboardStatsModel
    {
        public int TotalPackages { get; set; }
        public int ActivePackages { get; set; }
        public double AvgPrice { get; set; }
        
        public int NewBookings { get; set; }
        public decimal TotalRevenue { get; set; }
        public int PendingMedia { get; set; }

        public bool IsProfileComplete { get; set; }
        public int ProfileCompletionPercent { get; set; }

        public List<Models.Package.PackageResponseModel> Packages { get; set; } = new();
    }
}
