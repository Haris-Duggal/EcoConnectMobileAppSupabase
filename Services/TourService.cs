using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using IServices;
using Models;
using Models.Tour;

namespace Services
{
    public class TourService : ITourService
    {
        private readonly HttpClient _http;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public TourService(HttpClient http)
        {
            _http = http;
        }

        public async Task<List<TourPackageModel>> GetFeaturedToursAsync()
        {
            try
            {
                var response = await _http.PostAsJsonAsync("rpc/sp_api_marketplace_gettours", new { });
                if (response.IsSuccessStatusCode)
                {
                    var tours = await response.Content.ReadFromJsonAsync<List<TourPackageModel>>(_jsonOptions) ?? new List<TourPackageModel>();
                    if (tours.Count > 0)
                    {
                        await EnrichToursMetadataAsync(tours);
                    }
                    return tours;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching featured tours: {ex.Message}");
            }
            return new List<TourPackageModel>();
        }

        private async Task EnrichToursMetadataAsync(List<TourPackageModel> tours)
        {
            try
            {
                var scheduleIdsCsv = string.Join(",", tours.Select(t => t.ScheduleId).Distinct());
                var enrichUrl = $"packageschedules?scheduleid=in.({scheduleIdsCsv})&select=scheduleid,maxparticipants,agencies(isverified),bookings(status),packages(packageid,averagerating,totalreviewscount,packageservices(services(servicename)))";
                var metaRows = await _http.GetFromJsonAsync<List<ScheduleEnrichDto>>(enrichUrl, _jsonOptions);
                if (metaRows == null)
                    return;

                var lookup = metaRows.ToDictionary(m => m.ScheduleId, m => m);
                foreach (var tour in tours)
                {
                    tour.CoverImage ??= string.Empty;
                    tour.AgencyName ??= string.Empty;
                    tour.Title ??= string.Empty;

                    if (lookup.TryGetValue(tour.ScheduleId, out var meta))
                    {
                        var activeBookings = meta.Bookings?.Count(b =>
                            !string.Equals(b.Status, "Cancelled", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(b.Status, "Rejected", StringComparison.OrdinalIgnoreCase)) ?? 0;

                        if (meta.MaxParticipants > 0)
                        {
                            tour.SpotsLeft = Math.Max(0, meta.MaxParticipants - activeBookings);
                        }

                        if (meta.Agencies != null)
                        {
                            tour.IsGuideVerified = meta.Agencies.IsVerified;
                        }

                        var pkg = meta.Packages;
                        if (pkg != null)
                        {
                            if (pkg.AverageRating > 0)
                                tour.Rating = Math.Round((double)pkg.AverageRating, 1);

                            if (pkg.TotalReviewsCount > 0)
                                tour.ReviewsCount = pkg.TotalReviewsCount;

                            var firstService = pkg.PackageServices?
                                .Select(ps => ps.Services?.ServiceName)
                                .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));

                            if (!string.IsNullOrWhiteSpace(firstService))
                            {
                                tour.IncludedFeature = firstService!;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error enriching tour metadata: {ex.Message}");
            }
        }

        public async Task<TourDetailsModel?> GetTourDetailsAsync(int scheduleId)
        {
            try
            {
                var response = await _http.PostAsJsonAsync(
                    "rpc/sp_api_marketplace_gettourdetails",
                    new { p_schedule_id = scheduleId });

                if (!response.IsSuccessStatusCode)
                    return null;

                var envelope = await response.Content.ReadFromJsonAsync<TourDetailsRpcEnvelope>(_jsonOptions);
                if (envelope?.TourInfo == null)
                    return null;

                var info = envelope.TourInfo;
                return new TourDetailsModel
                {
                    ScheduleId = info.ScheduleId,
                    PackageId = info.PackageId ?? string.Empty,
                    Title = info.Title ?? string.Empty,
                    CoverImage = info.CoverImage ?? string.Empty,
                    StartDate = info.StartDate,
                    StartTime = info.StartTime,
                    EndDate = info.EndDate,
                    Price = info.Price,
                    AgencyName = info.AgencyName ?? string.Empty,
                    AgencyLogo = info.AgencyLogo ?? string.Empty,
                    TotalSeats = info.TotalSeats,
                    AvailableSeats = info.AvailableSeats,
                    Days = info.Days,
                    Nights = info.Nights,
                    AverageRating = info.AverageRating,
                    Itinerary = envelope.Itinerary ?? new List<TourItineraryModel>(),
                    Services = envelope.Services?
                        .Select(s => s.ServiceName)
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .Select(s => s!)
                        .ToList() ?? new List<string>(),
                    Addons = envelope.Addons ?? new List<TourAddonModel>(),
                    Images = envelope.Images ?? new List<TourImageModel>()
                };
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching tour details for schedule {scheduleId}: {ex.Message}");
                return null;
            }
        }

        private class ScheduleEnrichDto
        {
            public int ScheduleId { get; set; }
            public int MaxParticipants { get; set; }
            public AgencyVerifiedDto? Agencies { get; set; }
            public List<BookingStatusDto>? Bookings { get; set; }
            public PackageEnrichDto? Packages { get; set; }
        }

        private class AgencyVerifiedDto
        {
            public bool IsVerified { get; set; }
        }

        private class BookingStatusDto
        {
            public string? Status { get; set; }
        }

        private class PackageEnrichDto
        {
            public string? PackageId { get; set; }
            public decimal AverageRating { get; set; }
            public int TotalReviewsCount { get; set; }
            public List<PackageServiceNestedDto>? PackageServices { get; set; }
        }

        private class PackageServiceNestedDto
        {
            public ServiceItemDto? Services { get; set; }
        }

        private class TourDetailsRpcEnvelope
        {
            public TourInfoDto? TourInfo { get; set; }
            public List<TourItineraryModel>? Itinerary { get; set; }
            public List<ServiceItemDto>? Services { get; set; }
            public List<TourAddonModel>? Addons { get; set; }
            public List<TourImageModel>? Images { get; set; }
        }

        private class TourInfoDto
        {
            public int ScheduleId { get; set; }
            public string? PackageId { get; set; }
            public string? Title { get; set; }
            public string? CoverImage { get; set; }
            public DateTime StartDate { get; set; }
            public TimeSpan StartTime { get; set; }
            public DateTime EndDate { get; set; }
            public decimal Price { get; set; }
            public string? AgencyName { get; set; }
            public string? AgencyLogo { get; set; }
            public int TotalSeats { get; set; }
            public int AvailableSeats { get; set; }
            public int Days { get; set; }
            public int Nights { get; set; }
            public decimal AverageRating { get; set; }
        }

        private class ServiceItemDto
        {
            public string? ServiceName { get; set; }
        }
    }
}
