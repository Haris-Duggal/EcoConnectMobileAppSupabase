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
                            var bookings = await _http.GetFromJsonAsync<List<ScheduleBookingStatusDto>>(
                                $"bookings?scheduleid=in.({schedIdsCsv})&select=scheduleid,status",
                                _jsonOptions);

                            if (bookings != null)
                            {
                                var counts = bookings
                                    .Where(b => !string.Equals(b.Status, "Cancelled", System.StringComparison.OrdinalIgnoreCase) &&
                                                !string.Equals(b.Status, "Rejected", System.StringComparison.OrdinalIgnoreCase))
                                    .GroupBy(b => b.ScheduleId)
                                    .ToDictionary(g => g.Key, g => g.Count());

                                foreach (var sched in schedules)
                                {
                                    if (counts.TryGetValue(sched.ScheduleId, out var booked))
                                        sched.BookedSeats = booked;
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

        private class ScheduleBookingStatusDto
        {
            public int ScheduleId { get; set; }
            public string? Status { get; set; }
        }
    }
}
