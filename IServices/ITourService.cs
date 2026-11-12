using System.Collections.Generic;
using System.Threading.Tasks;
using Models;

namespace IServices
{
    public interface ITourService
    {
        Task<List<TourPackageModel>> GetFeaturedToursAsync();
        Task<TourDetailsModel?> GetTourDetailsAsync(int scheduleId);
    }
}
