using System.Collections.Generic;
using System.Threading.Tasks;
using Models;
using Models.Tour;

namespace IServices
{
    public interface ITourService
    {
        Task<List<TourPackageModel>> GetFeaturedToursAsync();
        Task<TourDetailsModel?> GetTourDetailsAsync(int scheduleId);
        Task<TripCodeLookupResultModel> LookupTourByCodeAsync(string tripCode);
    }
}
