using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using IServices;
using Models.Package;

namespace Services
{
    public class ScheduleService : IScheduleService
    {
        private readonly HttpClient _http;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public ScheduleService(HttpClient http)
        {
            _http = http;
        }

        public async Task<List<ScheduleResponseModel>> GetAgencySchedulesAsync(string agencyId)
        {
            try
            {
                var response = await _http.PostAsJsonAsync(
                    "rpc/sp_api_package_getschedulesbyagencyid",
                    new { p_agency_id = agencyId });

                if (response.IsSuccessStatusCode)
                {
                    var schedules = await response.Content.ReadFromJsonAsync<List<ScheduleResponseModel>>(_jsonOptions)
                                    ?? new List<ScheduleResponseModel>();

                    if (schedules.Count > 0)
                    {
                        try
                        {
                            var schedIdsCsv = string.Join(",", schedules.Select(s => s.ScheduleId).Distinct());
                            var bookingsTask = _http.GetFromJsonAsync<List<ScheduleBookingStatusDto>>(
                                $"bookings?scheduleid=in.({schedIdsCsv})&select=scheduleid,status",
                                _jsonOptions);
                            var metaTask = _http.GetFromJsonAsync<List<ScheduleAccessMetaDto>>(
                                $"packageschedules?scheduleid=in.({schedIdsCsv})&select=scheduleid,tripcode,isprivate,autoapprovewithcode",
                                _jsonOptions);

                            await Task.WhenAll(bookingsTask, metaTask);

                            var bookings = bookingsTask.Result;
                            if (bookings != null)
                            {
                                var counts = bookings
                                    .Where(b => !string.Equals(b.Status, "Cancelled", StringComparison.OrdinalIgnoreCase) &&
                                                !string.Equals(b.Status, "Rejected", StringComparison.OrdinalIgnoreCase))
                                    .GroupBy(b => b.ScheduleId)
                                    .ToDictionary(g => g.Key, g => g.Count());

                                foreach (var sched in schedules)
                                {
                                    if (counts.TryGetValue(sched.ScheduleId, out var booked))
                                        sched.BookedSeats = booked;
                                }
                            }

                            var metaRows = metaTask.Result;
                            if (metaRows != null)
                            {
                                var metaLookup = metaRows.ToDictionary(m => m.ScheduleId, m => m);
                                foreach (var sched in schedules)
                                {
                                    if (metaLookup.TryGetValue(sched.ScheduleId, out var meta))
                                    {
                                        sched.TripCode = meta.TripCode ?? string.Empty;
                                        sched.IsPrivate = meta.IsPrivate;
                                        sched.AutoApproveWithCode = meta.AutoApproveWithCode;
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    return schedules;
                }
            }
            catch
            {
                // Ignore API errors
            }

            return new List<ScheduleResponseModel>();
        }

        public async Task<string?> RegenerateTripCodeAsync(int scheduleId, string agencyId)
        {
            try
            {
                var response = await _http.PostAsJsonAsync(
                    "rpc/sp_api_agency_regenerate_tripcode",
                    new { p_schedule_id = scheduleId, p_agency_id = agencyId });

                if (response.IsSuccessStatusCode)
                {
                    var code = await response.Content.ReadFromJsonAsync<string>(_jsonOptions);
                    return string.IsNullOrWhiteSpace(code) ? null : code.Trim();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error regenerating trip code: {ex.Message}");
            }
            return null;
        }

        public async Task<bool> UpdateScheduleAccessAsync(int scheduleId, string agencyId, bool isPrivate, bool autoApproveWithCode)
        {
            try
            {
                var response = await _http.PostAsJsonAsync(
                    "rpc/sp_api_agency_update_schedule_access",
                    new
                    {
                        p_schedule_id = scheduleId,
                        p_agency_id = agencyId,
                        p_is_private = isPrivate,
                        p_auto_approve_with_code = autoApproveWithCode
                    });

                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadFromJsonAsync<bool>(_jsonOptions);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error updating schedule access: {ex.Message}");
            }
            return false;
        }

        private class ScheduleBookingStatusDto
        {
            public int ScheduleId { get; set; }
            public string? Status { get; set; }
        }

        private class ScheduleAccessMetaDto
        {
            public int ScheduleId { get; set; }
            public string? TripCode { get; set; }
            public bool IsPrivate { get; set; }
            public bool AutoApproveWithCode { get; set; }
        }
    }
}
