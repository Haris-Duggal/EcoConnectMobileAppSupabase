using Models;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace IServices
{
    public interface IFeedService
    {
        Task<List<PostModel>> GetTimelineAsync(string googleUserId);
        Task<List<PostModel>> GetAgencyPostsAsync(string agencyId);
        Task<List<StoryModel>> GetActiveStoriesAsync();
        Task<List<StoryModel>> GetAgencyStoriesAsync(string agencyId, bool? isArchived = null);
        Task<bool> ToggleLikeAsync(string googleUserId, long postId);
        Task<CommentModel> AddCommentAsync(string googleUserId, long postId, string text);
        Task<PostModel> CreatePostAsync(string agencyId, PostRequestModel request);
        Task<StoryModel> CreateStoryAsync(string agencyId, StoryRequestModel request);
        Task<bool> DeletePostAsync(long postId, string? agencyId = null);
        Task<bool> DeleteStoryAsync(long storyId, string? agencyId = null);
        Task<string?> UploadFeedMediaAsync(string agencyId, System.IO.Stream fileStream, string fileName, string contentType);
    }
}
