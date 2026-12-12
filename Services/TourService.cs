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
        private readonly LocalOfflineDbService? _offlineDb;
        private readonly IConnectivityService? _connectivity;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public TourService(HttpClient http, LocalOfflineDbService? offlineDb = null, IConnectivityService? connectivity = null)
        {
            _http = http;
            _offlineDb = offlineDb;
            _connectivity = connectivity;
        }

        public async Task<List<TourPackageModel>> GetFeaturedToursAsync()
        {
            if (_connectivity != null && !_connectivity.IsOnline)
            {
                return _offlineDb != null
                    ? await _offlineDb.GetMarketplaceToursAsync()
                    : new List<TourPackageModel>();
            }

            try
            {
                var response = await _http.PostAsJsonAsync("rpc/sp_api_marketplace_gettours", new { });
                if (response.IsSuccessStatusCode)
                {
                    var tours = await response.Content.ReadFromJsonAsync<List<TourPackageModel>>(_jsonOptions) ?? new List<TourPackageModel>();
                    if (tours.Count > 0)
                    {
                        foreach (var tour in tours)
                        {
                            tour.CoverImage ??= string.Empty;
                            tour.AgencyName ??= string.Empty;
                            tour.Title ??= string.Empty;
                            tour.IncludedFeature = string.IsNullOrWhiteSpace(tour.IncludedFeature) ? "Guided Tour" : tour.IncludedFeature;
                        }

                        if (tours.Any(t => string.IsNullOrWhiteSpace(t.OriginCityName) || t.Days <= 0))
                        {
                            await EnrichToursMetadataAsync(tours);
                        }
                    }

                    if (_offlineDb != null)
                    {
                        await _offlineDb.SaveMarketplaceToursAsync(tours);
                    }

                    return tours;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching featured tours: {ex.Message}");
            }

            if (_offlineDb != null)
            {
                return await _offlineDb.GetMarketplaceToursAsync();
            }

            return new List<TourPackageModel>();
        }

        private async Task<Dictionary<int, string>> LoadCityLookupAsync()
        {
            try
            {
                var cities = await _http.GetFromJsonAsync<List<CityLookupDto>>(
                    "cities?select=cityid,cityname",
                    _jsonOptions);
                if (cities != null)
                {
                    return cities
                        .Where(c => c.CityId > 0 && !string.IsNullOrWhiteSpace(c.CityName))
                        .ToDictionary(c => c.CityId, c => c.CityName!);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching cities lookup: {ex.Message}");
            }
            return new Dictionary<int, string>();
        }

        private async Task EnrichToursMetadataAsync(List<TourPackageModel> tours)
        {
            try
            {
                var scheduleIdsCsv = string.Join(",", tours.Select(t => t.ScheduleId).Distinct());
                var enrichUrl = $"packageschedules?scheduleid=in.({scheduleIdsCsv})&select=scheduleid,tripcode,maxparticipants,agencies(isverified),bookings(status),packages(packageid,days,nights,origincityid,destinationcityid,averagerating,totalreviewscount,packageservices(services(servicename)))";

                var metaTask = _http.GetFromJsonAsync<List<ScheduleEnrichDto>>(enrichUrl, _jsonOptions);
                var citiesTask = LoadCityLookupAsync();
                await Task.WhenAll(metaTask, citiesTask);

                var metaRows = metaTask.Result;
                var cityLookup = citiesTask.Result;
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
                        if (!string.IsNullOrWhiteSpace(meta.TripCode))
                            tour.TripCode = meta.TripCode!;

                        var activeBookings = meta.Bookings?.Count(b =>
                            !string.Equals(b.Status, "Cancelled", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(b.Status, "Rejected", StringComparison.OrdinalIgnoreCase)) ?? 0;

                        if (meta.MaxParticipants > 0)
                        {
                            tour.MaxParticipants = meta.MaxParticipants;
                            tour.SpotsLeft = Math.Max(0, meta.MaxParticipants - activeBookings);
                        }

                        if (meta.Agencies != null)
                        {
                            tour.IsGuideVerified = meta.Agencies.IsVerified;
                        }

                        var pkg = meta.Packages;
                        if (pkg != null)
                        {
                            tour.Days = pkg.Days;
                            tour.Nights = pkg.Nights;

                            if (pkg.OriginCityId.HasValue && cityLookup.TryGetValue(pkg.OriginCityId.Value, out var originName))
                                tour.OriginCityName = originName;

                            if (pkg.DestinationCityId.HasValue && cityLookup.TryGetValue(pkg.DestinationCityId.Value, out var destName))
                                tour.DestinationCityName = destName;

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
            if (_connectivity != null && !_connectivity.IsOnline)
            {
                return _offlineDb != null
                    ? (await _offlineDb.GetItineraryAsync(scheduleId)).Details
                    : null;
            }

            try
            {
                var response = await _http.PostAsJsonAsync(
                    "rpc/sp_api_marketplace_gettourdetails",
                    new { p_schedule_id = scheduleId });
                if (!response.IsSuccessStatusCode)
                {
                    return _offlineDb != null
                        ? (await _offlineDb.GetItineraryAsync(scheduleId)).Details
                        : null;
                }

                var envelope = await response.Content.ReadFromJsonAsync<TourDetailsRpcEnvelope>(_jsonOptions);
                if (envelope?.TourInfo == null)
                {
                    return _offlineDb != null
                        ? (await _offlineDb.GetItineraryAsync(scheduleId)).Details
                        : null;
                }

                var info = envelope.TourInfo;
                var originCity = info.OriginCityName ?? string.Empty;
                var destCity = info.DestinationCityName ?? string.Empty;
                var reviewsCount = info.ReviewsCount ?? 0;
                var specialNotes = info.SpecialNotes;
                var isAgencyVerified = info.IsAgencyVerified ?? true;
                var tripCode = info.TripCode ?? string.Empty;
                var isPrivate = info.IsPrivate ?? false;
                var autoApproveWithCode = info.AutoApproveWithCode ?? false;

                if (string.IsNullOrWhiteSpace(originCity) && string.IsNullOrWhiteSpace(destCity))
                {
                    try
                    {
                        var metaTask = _http.GetFromJsonAsync<List<ScheduleEnrichDto>>(
                            $"packageschedules?scheduleid=eq.{scheduleId}&select=scheduleid,specialnotes,tripcode,isprivate,autoapprovewithcode,agencies(isverified),packages(packageid,origincityid,destinationcityid,totalreviewscount)",
                            _jsonOptions);
                        var citiesTask = LoadCityLookupAsync();
                        await Task.WhenAll(metaTask, citiesTask);

                        var extraMeta = metaTask.Result?.FirstOrDefault();
                        var cityLookup = citiesTask.Result;

                        if (extraMeta?.Packages != null)
                        {
                            if (extraMeta.Packages.OriginCityId.HasValue && cityLookup.TryGetValue(extraMeta.Packages.OriginCityId.Value, out var o))
                                originCity = o;
                            if (extraMeta.Packages.DestinationCityId.HasValue && cityLookup.TryGetValue(extraMeta.Packages.DestinationCityId.Value, out var d))
                                destCity = d;
                            if (reviewsCount == 0)
                                reviewsCount = extraMeta.Packages.TotalReviewsCount;
                        }

                        specialNotes ??= extraMeta?.SpecialNotes;
                        if (string.IsNullOrWhiteSpace(tripCode) && !string.IsNullOrWhiteSpace(extraMeta?.TripCode))
                            tripCode = extraMeta!.TripCode!;
                        if (info.IsPrivate == null && extraMeta != null)
                            isPrivate = extraMeta.IsPrivate;
                        if (info.AutoApproveWithCode == null && extraMeta != null)
                            autoApproveWithCode = extraMeta.AutoApproveWithCode;
                        if (info.IsAgencyVerified == null && extraMeta?.Agencies != null)
                            isAgencyVerified = extraMeta.Agencies.IsVerified;
                    }
                    catch (Exception enrichEx)
                    {
                        Console.WriteLine($"Secondary tour enrichment skipped for {scheduleId}: {enrichEx.Message}");
                    }
                }

                var images = envelope.Images ?? new List<TourImageModel>();
                if (images.Count == 0 && !string.IsNullOrWhiteSpace(info.CoverImage))
                {
                    images.Add(new TourImageModel { ImageUrl = info.CoverImage, IsThumbnail = true });
                }

                var details = new TourDetailsModel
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
                    ReviewsCount = reviewsCount,
                    OriginCityName = originCity,
                    DestinationCityName = destCity,
                    SpecialNotes = specialNotes,
                    IsAgencyVerified = isAgencyVerified,
                    TripCode = tripCode,
                    IsPrivate = isPrivate,
                    AutoApproveWithCode = autoApproveWithCode,
                    Itinerary = envelope.Itinerary ?? new List<TourItineraryModel>(),
                    Services = envelope.Services?
                        .Select(s => s.ServiceName)
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .Select(s => s!)
                        .ToList() ?? new List<string>(),
                    Addons = envelope.Addons ?? new List<TourAddonModel>(),
                    Images = images
                };

                if (_offlineDb != null)
                {
                    await _offlineDb.SaveItineraryAsync(details);
                }

                return details;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching tour details for schedule {scheduleId}: {ex.Message}");
                if (_offlineDb != null)
                {
                    return (await _offlineDb.GetItineraryAsync(scheduleId)).Details;
                }
                return null;
            }
        }

        public async Task<TripCodeLookupResultModel> LookupTourByCodeAsync(string tripCode)
        {
            if (string.IsNullOrWhiteSpace(tripCode))
            {
                return new TripCodeLookupResultModel
                {
                    Found = false,
                    CanOpen = false,
                    StatusReason = "EMPTY",
                    Message = "Please enter a trip code."
                };
            }

            try
            {
                var response = await _http.PostAsJsonAsync(
                    "rpc/sp_api_marketplace_lookup_tripcode",
                    new { p_trip_code = tripCode.Trim() });

                if (response.IsSuccessStatusCode)
                {
                    var result = await response.Content.ReadFromJsonAsync<TripCodeLookupResultModel>(_jsonOptions);
                    if (result != null)
                        return result;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error looking up trip code {tripCode}: {ex.Message}");
            }

            return new TripCodeLookupResultModel
            {
                Found = false,
                CanOpen = false,
                StatusReason = "ERROR",
                Message = "Unable to verify this trip code right now. Please check your internet connection."
            };
        }

        private class CityLookupDto
        {
            public int CityId { get; set; }
            public string? CityName { get; set; }
        }

        private class ScheduleEnrichDto
        {
            public int ScheduleId { get; set; }
            public int MaxParticipants { get; set; }
            public string? SpecialNotes { get; set; }
            public string? TripCode { get; set; }
            public bool IsPrivate { get; set; }
            public bool AutoApproveWithCode { get; set; }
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
            public int Days { get; set; }
            public int Nights { get; set; }
            public int? OriginCityId { get; set; }
            public int? DestinationCityId { get; set; }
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
            public int? ReviewsCount { get; set; }
            public string? OriginCityName { get; set; }
            public string? DestinationCityName { get; set; }
            public string? SpecialNotes { get; set; }
            public bool? IsAgencyVerified { get; set; }
            public string? TripCode { get; set; }
            public bool? IsPrivate { get; set; }
            public bool? AutoApproveWithCode { get; set; }
        }

        private class ServiceItemDto
        {
            public string? ServiceName { get; set; }
        }
    }
}
