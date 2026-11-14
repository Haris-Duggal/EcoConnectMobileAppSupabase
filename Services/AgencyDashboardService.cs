using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using IServices;
using Models;
using Models.Agency;
using Models.Booking;
using Models.Package;

namespace Services
{
    public class AgencyDashboardService : IAgencyDashboardService
    {
        private readonly HttpClient _httpClient;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public AgencyDashboardService(HttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public async Task<AgencyDashboardStatsModel> GetDashboardStatsAsync(string agencyId, string googleUserId)
        {
            var stats = new AgencyDashboardStatsModel();

            // 1. Get Agency Profile Details (and resolve agencyId if missing)
            if (!string.IsNullOrEmpty(googleUserId))
            {
                try
                {
                    var response = await _httpClient.PostAsJsonAsync(
                        "rpc/sp_api_getagencybygoogleuserid",
                        new { p_google_user_id = googleUserId });

                    if (response.IsSuccessStatusCode)
                    {
                        var rows = await response.Content.ReadFromJsonAsync<List<AgencyResponseModel>>(_jsonOptions);
                        var agency = rows?.FirstOrDefault();

                        if (agency != null)
                        {
                            if (string.IsNullOrEmpty(agencyId) && !string.IsNullOrEmpty(agency.AgencyId))
                            {
                                agencyId = agency.AgencyId;
                            }

                            var hasLogo = !string.IsNullOrWhiteSpace(agency.LogoUrl);
                            var hasCover = !string.IsNullOrWhiteSpace(agency.CoverUrl);

                            var percent = 60;
                            if (hasLogo) percent += 20;
                            if (hasCover) percent += 20;

                            stats.ProfileCompletionPercent = percent;
                            stats.IsProfileComplete = hasLogo && hasCover;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error fetching agency profile: {ex.Message}");
                }
            }

            // 2. Get Packages & Stops count
            if (!string.IsNullOrEmpty(agencyId))
            {
                try
                {
                    var pkgRes = await _httpClient.PostAsJsonAsync(
                        "rpc/sp_api_package_getpackagesbyagencyid",
                        new { p_agency_id = agencyId });

                    var packages = pkgRes.IsSuccessStatusCode
                        ? (await pkgRes.Content.ReadFromJsonAsync<List<PackageResponseModel>>(_jsonOptions) ?? new List<PackageResponseModel>())
                        : new List<PackageResponseModel>();

                    if (packages.Count > 0)
                    {
                        var pkgIdsCsv = string.Join(",", packages.Select(p => p.PackageId));
                        try
                        {
                            var stops = await _httpClient.GetFromJsonAsync<List<StopCountRow>>(
                                $"packagestops?packageid=in.({pkgIdsCsv})&select=packageid,stopid",
                                _jsonOptions);
                            if (stops != null)
                            {
                                var counts = stops.GroupBy(s => s.PackageId)
                                                  .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
                                foreach (var p in packages)
                                {
                                    if (counts.TryGetValue(p.PackageId, out var c))
                                        p.Stops = c;
                                }
                            }
                        }
                        catch { }
                    }

                    stats.Packages = packages;
                    stats.TotalPackages = packages.Count;
                    stats.ActivePackages = packages.Count(p => p.IsActive);
                    stats.AvgPrice = packages.Any() ? packages.Average(p => (double)p.BasePrice) : 0;
                    stats.PendingMedia = packages.Count(p => string.IsNullOrEmpty(p.ThumbnailUrl));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error fetching agency packages: {ex.Message}");
                }
            }

            // 3. Get Schedules to compute Bookings & Revenue
            if (!string.IsNullOrEmpty(agencyId))
            {
                try
                {
                    var schedRes = await _httpClient.PostAsJsonAsync(
                        "rpc/sp_api_package_getschedulesbyagencyid",
                        new { p_agency_id = agencyId });

                    var schedules = schedRes.IsSuccessStatusCode
                        ? (await schedRes.Content.ReadFromJsonAsync<List<ScheduleResponseModel>>(_jsonOptions) ?? new List<ScheduleResponseModel>())
                        : new List<ScheduleResponseModel>();

                    int newBookings = 0;
                    decimal totalRevenue = 0;

                    if (schedules.Count > 0)
                    {
                        var schedIdsCsv = string.Join(",", schedules.Select(s => s.ScheduleId));
                        var bookings = await _httpClient.GetFromJsonAsync<List<BookingSummaryRow>>(
                            $"bookings?scheduleid=in.({schedIdsCsv})&select=bookingid,scheduleid,totalamount,status",
                            _jsonOptions) ?? new List<BookingSummaryRow>();

                        foreach (var booking in bookings)
                        {
                            if (string.Equals(booking.Status, "Pending", StringComparison.OrdinalIgnoreCase))
                            {
                                newBookings++;
                            }
                            else if (string.Equals(booking.Status, "Confirmed", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(booking.Status, "Paid", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(booking.Status, "Completed", StringComparison.OrdinalIgnoreCase))
                            {
                                totalRevenue += booking.TotalAmount;
                            }
                        }
                    }

                    stats.NewBookings = newBookings;
                    stats.TotalRevenue = totalRevenue;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error fetching agency schedules: {ex.Message}");
                }
            }

            return stats;
        }

        public async Task<List<PackageImageResponseModel>> GetPackageImagesAsync(string packageId)
        {
            if (string.IsNullOrWhiteSpace(packageId))
                return new List<PackageImageResponseModel>();

            try
            {
                return await _httpClient.GetFromJsonAsync<List<PackageImageResponseModel>>(
                    $"packageimages?packageid=eq.{Uri.EscapeDataString(packageId)}&order=displayorder.asc",
                    _jsonOptions) ?? new List<PackageImageResponseModel>();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching package images: {ex.Message}");
                return new List<PackageImageResponseModel>();
            }
        }

        private class StopCountRow
        {
            public string PackageId { get; set; } = string.Empty;
            public int StopId { get; set; }
        }

        private class BookingSummaryRow
        {
            public long BookingId { get; set; }
            public int ScheduleId { get; set; }
            public decimal TotalAmount { get; set; }
            public string? Status { get; set; }
        }
    }
}
