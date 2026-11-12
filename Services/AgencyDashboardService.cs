using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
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

        public AgencyDashboardService(HttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public async Task<AgencyDashboardStatsModel> GetDashboardStatsAsync(string agencyId, string googleUserId)
        {
            var stats = new AgencyDashboardStatsModel();

            // 0. Ensure AgencyId is resolved if not passed
            if (string.IsNullOrEmpty(agencyId) && !string.IsNullOrEmpty(googleUserId))
            {
                try
                {
                    var profile = await _httpClient.GetFromJsonAsync<AgencyResponseModel>($"api/Agencies/user/{googleUserId}");
                    if (profile != null && !string.IsNullOrEmpty(profile.AgencyId))
                    {
                        agencyId = profile.AgencyId;
                    }
                }
                catch { }
            }

            // 1. Get Agency Profile Details
            if (!string.IsNullOrEmpty(googleUserId))
            {
                try
                {
                    var agencyUrl = $"api/Agencies/user/{googleUserId}";
                    var agency = await _httpClient.GetFromJsonAsync<AgencyResponseModel>(agencyUrl);

                    if (agency != null)
                    {
                        var hasLogo = !string.IsNullOrWhiteSpace(agency.LogoUrl);
                        var hasCover = !string.IsNullOrWhiteSpace(agency.CoverUrl);

                        var percent = 60;
                        if (hasLogo) percent += 20;
                        if (hasCover) percent += 20;

                        stats.ProfileCompletionPercent = percent;
                        stats.IsProfileComplete = hasLogo && hasCover;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error fetching agency profile: {ex.Message}");
                }
            }

            // 2. Get Packages
            if (!string.IsNullOrEmpty(agencyId))
            {
                try
                {
                    var packagesUrl = $"api/Packages/agency/{agencyId}";
                    var packages = await _httpClient.GetFromJsonAsync<List<PackageResponseModel>>(packagesUrl);
                    
                    if (packages == null || packages.Count == 0)
                    {
                        // Fallback to singular
                        packages = await _httpClient.GetFromJsonAsync<List<PackageResponseModel>>($"api/Package/agency/{agencyId}") ?? new List<PackageResponseModel>();
                    }

                    stats.Packages = packages;
                    stats.TotalPackages = packages.Count;
                    stats.ActivePackages = packages.Count(p => p.IsActive);
                    stats.AvgPrice = packages.Any() ? packages.Average(p => (double)p.BasePrice) : 0;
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
                    var schedulesUrl = $"api/PackageSchedule/agency/{agencyId}";
                    var schedules = await _httpClient.GetFromJsonAsync<List<ScheduleResponseModel>>(schedulesUrl) ?? new List<ScheduleResponseModel>();

                    int newBookings = 0;
                    decimal totalRevenue = 0;

                    foreach (var schedule in schedules)
                    {
                        try
                        {
                            var bookingsUrl = $"api/Bookings/agency/{agencyId}/schedule/{schedule.ScheduleId}";
                            var bookings = await _httpClient.GetFromJsonAsync<List<BookingResponseModel>>(bookingsUrl) ?? new List<BookingResponseModel>();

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
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Error fetching bookings for schedule {schedule.ScheduleId}: {ex.Message}");
                        }
                    }

                    stats.NewBookings = newBookings;
                    stats.TotalRevenue = totalRevenue;
                    stats.PendingMedia = 0;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error fetching agency schedules: {ex.Message}");
                }
            }

            return stats;
        }
    }
}
