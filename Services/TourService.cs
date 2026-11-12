using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using IServices;
using Models;

namespace Services
{
    public class TourService : ITourService
    {
        private readonly HttpClient _http;

        public TourService(HttpClient http)
        {
            _http = http;
        }

        public async Task<List<TourPackageModel>> GetFeaturedToursAsync()
        {
            try
            {
                var tours = await _http.GetFromJsonAsync<List<TourPackageModel>>("api/Marketplace/tours");
                return tours ?? new List<TourPackageModel>();
            }
            catch
            {
                return new List<TourPackageModel>();
            }
        }

        public async Task<TourDetailsModel?> GetTourDetailsAsync(int scheduleId)
        {
            try
            {
                return await _http.GetFromJsonAsync<TourDetailsModel>($"api/Marketplace/tours/{scheduleId}/details");
            }
            catch
            {
                return null;
            }
        }
    }
}
