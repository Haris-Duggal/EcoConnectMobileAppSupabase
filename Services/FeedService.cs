using IServices;
using Models;
using System.Net.Http.Json;

namespace Services
{
    public class FeedService : IFeedService
    {
        private readonly HttpClient _httpClient;
        private readonly IAuthService _authService;

        public FeedService(HttpClient httpClient, IAuthService authService)
        {
            _httpClient = httpClient;
            _authService = authService;
        }

        public async Task<List<PostModel>> GetTimelineAsync(string googleUserId)
        {
            var response = await _httpClient.GetAsync($"api/SocialFeed/timeline/{googleUserId}");
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<List<PostModel>>() ?? new List<PostModel>();
            }
            return new List<PostModel>();
        }

        public async Task<List<PostModel>> GetAgencyPostsAsync(string agencyId)
        {
            var response = await _httpClient.GetAsync($"api/SocialFeed/agency/{agencyId}/posts");
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<List<PostModel>>() ?? new List<PostModel>();
            }
            return new List<PostModel>();
        }

        public async Task<List<StoryModel>> GetActiveStoriesAsync()
        {
            var response = await _httpClient.GetAsync("api/SocialFeed/stories");
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<List<StoryModel>>() ?? new List<StoryModel>();
            }
            return new List<StoryModel>();
        }

        public async Task<List<StoryModel>> GetAgencyStoriesAsync(string agencyId, bool? isArchived = null)
        {
            var url = $"api/SocialFeed/agency/{agencyId}/stories" + (isArchived.HasValue ? $"?archived={isArchived.Value}" : "");
            var response = await _httpClient.GetAsync(url);
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<List<StoryModel>>() ?? new List<StoryModel>();
            }
            return new List<StoryModel>();
        }

        public async Task<bool> ToggleLikeAsync(string googleUserId, long postId)
        {
            try
            {
                var response = await _httpClient.PostAsync($"api/SocialFeed/post/{postId}/like/user/{googleUserId}", null);
                return response.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        }

        public async Task<CommentModel> AddCommentAsync(string googleUserId, long postId, string text)
        {
            var request = new CommentRequestModel { Content = text, Text = text };
            var response = await _httpClient.PostAsJsonAsync($"api/SocialFeed/post/{postId}/comment/user/{googleUserId}", request);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<CommentModel>() ?? new CommentModel();
        }

        public async Task<PostModel> CreatePostAsync(string agencyId, PostRequestModel request)
        {
            var response = await _httpClient.PostAsJsonAsync($"api/SocialFeed/agency/{agencyId}/post", request);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<PostModel>() ?? new PostModel();
        }

        public async Task<StoryModel> CreateStoryAsync(string agencyId, StoryRequestModel request)
        {
            var response = await _httpClient.PostAsJsonAsync($"api/SocialFeed/agency/{agencyId}/story", request);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<StoryModel>() ?? new StoryModel();
        }

        public async Task<bool> DeletePostAsync(long postId, string? agencyId = null)
        {
            try
            {
                var url = $"api/SocialFeed/post/{postId}" + (!string.IsNullOrWhiteSpace(agencyId) ? $"?agencyId={agencyId}" : "");
                var response = await _httpClient.DeleteAsync(url);
                return response.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        }

        public async Task<bool> DeleteStoryAsync(long storyId, string? agencyId = null)
        {
            try
            {
                var url = $"api/SocialFeed/story/{storyId}" + (!string.IsNullOrWhiteSpace(agencyId) ? $"?agencyId={agencyId}" : "");
                var response = await _httpClient.DeleteAsync(url);
                return response.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        }

        public async Task<string?> UploadFeedMediaAsync(string agencyId, System.IO.Stream fileStream, string fileName, string contentType)
        {
            try
            {
                using var content = new MultipartFormDataContent();
                using var streamContent = new StreamContent(fileStream);
                streamContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
                content.Add(streamContent, "file", fileName);

                var response = await _httpClient.PostAsync($"api/SocialFeed/agency/{agencyId}/upload-media", content);

                if (response.IsSuccessStatusCode)
                {
                    var result = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                    return result.GetProperty("url").GetString();
                }
                return null;
            }
            catch
            {
                return null;
            }
        }
    }
}
