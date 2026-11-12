using System.Threading.Tasks;

namespace IServices
{
    public interface IGoogleAuthService
    {
        Task<string?> GetIdTokenAsync();
    }
}
