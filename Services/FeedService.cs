using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using IServices;
using Models;
using Models.Feed;
using Services.Serialization;

namespace Services
{
    public class FeedService : IFeedService
    {
        private readonly HttpClient _httpClient;
        private readonly IAuthService _authService;
        private readonly IR2StorageService _r2Storage;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public FeedService(HttpClient httpClient, IAuthService authService, IR2StorageService r2Storage)
        {
            _httpClient = httpClient;
            _authService = authService;
            _r2Storage = r2Storage;
        }

        private string? ResolveTouristId(string? suppliedId)
        {
            if (!string.IsNullOrWhiteSpace(suppliedId) && suppliedId.StartsWith("TR", StringComparison.OrdinalIgnoreCase))
                return suppliedId;
            return _authService.CurrentUser?.TouristId;
        }

        public async Task<List<PostModel>> GetTimelineAsync(string touristOrUserId)
        {
            var touristId = ResolveTouristId(touristOrUserId);
            try
            {
                var response = await _httpClient.PostAsJsonAsync(
                    "rpc/sp_api_feed_gettimeline_v2",
                    new { p_tourist_id = touristId ?? string.Empty });

                if (response.IsSuccessStatusCode)
                {
                    var rows = await response.Content.ReadFromJsonAsync<List<TimelineRpcRow>>(_jsonOptions) ?? new List<TimelineRpcRow>();
                    var posts = rows.Select(r => new PostModel
                    {
                        PostId = r.PostId,
                        AgencyId = r.AgencyId ?? string.Empty,
                        AgencyName = r.AgencyName ?? string.Empty,
                        AgencyLogoUrl = r.LogoUrl ?? string.Empty,
                        Location = r.Location ?? string.Empty,
                        ImageUrl = r.ImageUrl ?? string.Empty,
                        Caption = r.Content ?? string.Empty,
                        LikesCount = r.LikeCount,
                        CommentsCount = r.CommentCount,
                        IsLikedByMe = r.IsLikedByMe,
                        CreatedAt = r.CreatedAt,
                        RecentComments = r.CommentsJson ?? new List<CommentModel>()
                    }).ToList();

                    if (posts.Count > 0 && posts.Any(p => string.IsNullOrWhiteSpace(p.Location)))
                    {
                        try
                        {
                            var postIdsCsv = string.Join(",", posts.Select(p => p.PostId).Distinct());
                            var metaRows = await _httpClient.GetFromJsonAsync<List<PostJoinedRow>>(
                                $"posts?postid=in.({postIdsCsv})&select=postid,location,agencies(cities(cityname))",
                                _jsonOptions);
                            if (metaRows != null)
                            {
                                var lookup = metaRows.ToDictionary(m => m.PostId, m => m);
                                foreach (var post in posts)
                                {
                                    if (string.IsNullOrWhiteSpace(post.Location) && lookup.TryGetValue(post.PostId, out var meta))
                                    {
                                        post.Location = !string.IsNullOrWhiteSpace(meta.Location)
                                            ? meta.Location!
                                            : (meta.Agencies?.Cities?.CityName ?? string.Empty);
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    return posts;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching timeline: {ex.Message}");
            }
            return new List<PostModel>();
        }

        public async Task<List<PostModel>> GetAgencyPostsAsync(string agencyId)
        {
            if (string.IsNullOrWhiteSpace(agencyId))
                return new List<PostModel>();

            try
            {
                var viewerTouristId = _authService.CurrentUser?.TouristId ?? string.Empty;
                var url = $"posts?agencyid=eq.{Uri.EscapeDataString(agencyId)}&select=*,agencies(agencyname,logourl,isverified,cities(cityname)),likes(touristid),comments(commentid,postid,touristid,content,createdat,tourists(fullname,username,profileimageurl))&order=createdat.desc";
                var rows = await _httpClient.GetFromJsonAsync<List<PostJoinedRow>>(url, _jsonOptions) ?? new List<PostJoinedRow>();

                return rows.Select(r =>
                {
                    var likes = r.Likes ?? new List<PostLikeDto>();
                    var comments = r.Comments ?? new List<PostCommentJoinedDto>();
                    return new PostModel
                    {
                        PostId = r.PostId,
                        AgencyId = r.AgencyId ?? agencyId,
                        AgencyName = r.Agencies?.AgencyName ?? string.Empty,
                        AgencyLogoUrl = r.Agencies?.LogoUrl ?? string.Empty,
                        Location = !string.IsNullOrWhiteSpace(r.Location) ? r.Location : (r.Agencies?.Cities?.CityName ?? string.Empty),
                        ImageUrl = r.ImageUrl ?? string.Empty,
                        Caption = r.Content ?? string.Empty,
                        LikesCount = likes.Count,
                        CommentsCount = comments.Count,
                        IsLikedByMe = !string.IsNullOrEmpty(viewerTouristId) && likes.Any(l => string.Equals(l.TouristId, viewerTouristId, StringComparison.OrdinalIgnoreCase)),
                        CreatedAt = r.CreatedAt,
                        RecentComments = comments
                            .OrderByDescending(c => c.CreatedAt)
                            .Select(c => new CommentModel
                            {
                                CommentId = c.CommentId,
                                UserName = c.Tourists?.FullName ?? "Traveler",
                                Username = c.Tourists?.Username,
                                Text = c.Content ?? string.Empty,
                                CreatedAt = c.CreatedAt,
                                ProfileImageUrl = c.Tourists?.ProfileImageUrl
                            }).ToList()
                    };
                }).ToList();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching agency posts: {ex.Message}");
                return new List<PostModel>();
            }
        }

        public async Task<List<StoryModel>> GetActiveStoriesAsync()
        {
            try
            {
                var nowIso = Uri.EscapeDataString(DateTime.UtcNow.ToString("O"));
                var url = $"stories?expiresat=gt.{nowIso}&select=*,agencies(agencyname,logourl,isverified)&order=createdat.desc";
                var rows = await _httpClient.GetFromJsonAsync<List<StoryJoinedRow>>(url, _jsonOptions) ?? new List<StoryJoinedRow>();
                return rows.Select(MapStoryRow).ToList();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching active stories: {ex.Message}");
                return new List<StoryModel>();
            }
        }

        public async Task<List<StoryModel>> GetAgencyStoriesAsync(string agencyId, bool? isArchived = null)
        {
            if (string.IsNullOrWhiteSpace(agencyId))
                return new List<StoryModel>();

            try
            {
                var url = $"stories?agencyid=eq.{Uri.EscapeDataString(agencyId)}&select=*,agencies(agencyname,logourl,isverified)&order=createdat.desc";
                var rows = await _httpClient.GetFromJsonAsync<List<StoryJoinedRow>>(url, _jsonOptions) ?? new List<StoryJoinedRow>();
                var stories = rows.Select(MapStoryRow).ToList();

                if (isArchived.HasValue)
                {
                    stories = stories.Where(s => s.IsArchived == isArchived.Value).ToList();
                }

                return stories;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error fetching agency stories: {ex.Message}");
                return new List<StoryModel>();
            }
        }

        public async Task<bool> ToggleLikeAsync(string touristOrUserId, long postId)
        {
            var touristId = ResolveTouristId(touristOrUserId);
            if (string.IsNullOrWhiteSpace(touristId))
                return false;

            try
            {
                var existing = await _httpClient.GetFromJsonAsync<List<PostLikeDto>>(
                    $"likes?postid=eq.{postId}&touristid=eq.{Uri.EscapeDataString(touristId)}&select=touristid",
                    _jsonOptions);

                if (existing != null && existing.Count > 0)
                {
                    var delRes = await _httpClient.DeleteAsync($"likes?postid=eq.{postId}&touristid=eq.{Uri.EscapeDataString(touristId)}");
                    return delRes.IsSuccessStatusCode;
                }

                var insRes = await _httpClient.PostAsJsonAsync("likes", new
                {
                    postid = postId,
                    touristid = touristId
                });
                return insRes.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        }

        public async Task<CommentModel> AddCommentAsync(string touristOrUserId, long postId, string text)
        {
            var touristId = ResolveTouristId(touristOrUserId);
            if (string.IsNullOrWhiteSpace(touristId))
                throw new InvalidOperationException("A tourist profile is required to comment.");

            var payload = new
            {
                postid = postId,
                touristid = touristId,
                content = text
            };

            var req = new HttpRequestMessage(HttpMethod.Post, "comments")
            {
                Content = JsonContent.Create(payload)
            };
            req.Headers.Add("Prefer", "return=representation");

            var response = await _httpClient.SendAsync(req);
            response.EnsureSuccessStatusCode();

            var inserted = await response.Content.ReadFromJsonAsync<List<InsertedCommentRow>>(_jsonOptions);
            var row = inserted?.FirstOrDefault();

            return new CommentModel
            {
                CommentId = row?.CommentId ?? 0,
                UserName = !string.IsNullOrWhiteSpace(_authService.CurrentUser?.TouristFullName)
                    ? _authService.CurrentUser!.TouristFullName!
                    : "You",
                Username = _authService.CurrentUser?.TouristUsername,
                ProfileImageUrl = _authService.CurrentUser?.TouristAvatarUrl,
                Text = text,
                CreatedAt = row?.CreatedAt ?? DateTime.UtcNow
            };
        }

        public async Task<PostModel> CreatePostAsync(string agencyId, PostRequestModel request)
        {
            var payload = new
            {
                agencyid = agencyId,
                content = request.Content,
                imageurl = request.ImageUrl
            };

            var req = new HttpRequestMessage(HttpMethod.Post, "posts")
            {
                Content = JsonContent.Create(payload)
            };
            req.Headers.Add("Prefer", "return=representation");

            var response = await _httpClient.SendAsync(req);
            response.EnsureSuccessStatusCode();

            var inserted = await response.Content.ReadFromJsonAsync<List<PostJoinedRow>>(_jsonOptions);
            var row = inserted?.FirstOrDefault();

            return new PostModel
            {
                PostId = row?.PostId ?? 0,
                AgencyId = agencyId,
                Caption = request.Content,
                ImageUrl = request.ImageUrl ?? string.Empty,
                CreatedAt = row?.CreatedAt ?? DateTime.UtcNow
            };
        }

        public async Task<StoryModel> CreateStoryAsync(string agencyId, StoryRequestModel request)
        {
            var expiresAt = DateTime.UtcNow.AddHours(24);
            var payload = new
            {
                agencyid = agencyId,
                mediaurl = request.MediaUrl,
                expiresat = expiresAt
            };

            var req = new HttpRequestMessage(HttpMethod.Post, "stories")
            {
                Content = JsonContent.Create(payload)
            };
            req.Headers.Add("Prefer", "return=representation");

            var response = await _httpClient.SendAsync(req);
            response.EnsureSuccessStatusCode();

            var inserted = await response.Content.ReadFromJsonAsync<List<StoryJoinedRow>>(_jsonOptions);
            var row = inserted?.FirstOrDefault();

            return new StoryModel
            {
                StoryId = row?.StoryId ?? 0,
                AgencyId = agencyId,
                MediaUrl = request.MediaUrl,
                CreatedAt = row?.CreatedAt ?? DateTime.UtcNow,
                ExpiresAt = row?.ExpiresAt ?? expiresAt
            };
        }

        public async Task<bool> DeletePostAsync(long postId, string? agencyId = null)
        {
            try
            {
                var filter = $"postid=eq.{postId}" + (!string.IsNullOrWhiteSpace(agencyId) ? $"&agencyid=eq.{Uri.EscapeDataString(agencyId)}" : "");
                var existing = await _httpClient.GetFromJsonAsync<List<PostJoinedRow>>($"posts?{filter}&select=postid,imageurl", _jsonOptions);
                var oldUrl = existing?.FirstOrDefault()?.ImageUrl;

                if (!string.IsNullOrWhiteSpace(oldUrl))
                {
                    try
                    {
                        await _httpClient.PostAsJsonAsync("archivedmedia", new
                        {
                            sourcetype = "Post",
                            referenceid = postId.ToString(),
                            imageurl = oldUrl,
                            purgeafter = DateTime.UtcNow.AddDays(30)
                        });
                    }
                    catch { }
                }

                var response = await _httpClient.DeleteAsync($"posts?{filter}");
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
                var filter = $"storyid=eq.{storyId}" + (!string.IsNullOrWhiteSpace(agencyId) ? $"&agencyid=eq.{Uri.EscapeDataString(agencyId)}" : "");
                var existing = await _httpClient.GetFromJsonAsync<List<StoryJoinedRow>>($"stories?{filter}&select=storyid,mediaurl", _jsonOptions);
                var oldUrl = existing?.FirstOrDefault()?.MediaUrl;

                if (!string.IsNullOrWhiteSpace(oldUrl))
                {
                    try
                    {
                        await _httpClient.PostAsJsonAsync("archivedmedia", new
                        {
                            sourcetype = "Story",
                            referenceid = storyId.ToString(),
                            imageurl = oldUrl,
                            purgeafter = DateTime.UtcNow.AddDays(30)
                        });
                    }
                    catch { }
                }

                var response = await _httpClient.DeleteAsync($"stories?{filter}");
                return response.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        }

        public async Task<string?> UploadFeedMediaAsync(string agencyId, Stream fileStream, string fileName, string contentType)
        {
            try
            {
                return await _r2Storage.UploadImageAsync(fileStream, fileName, contentType, $"agencies/{agencyId}/feed");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error uploading feed media: {ex.Message}");
                return null;
            }
        }

        private static StoryModel MapStoryRow(StoryJoinedRow r)
        {
            return new StoryModel
            {
                StoryId = r.StoryId,
                AgencyId = r.AgencyId ?? string.Empty,
                AgencyName = r.Agencies?.AgencyName ?? string.Empty,
                LogoUrl = r.Agencies?.LogoUrl,
                IsVerified = r.Agencies?.IsVerified ?? false,
                MediaUrl = r.MediaUrl ?? string.Empty,
                CreatedAt = r.CreatedAt,
                ExpiresAt = r.ExpiresAt
            };
        }

        private class TimelineRpcRow
        {
            public long PostId { get; set; }
            public string? Content { get; set; }
            public string? ImageUrl { get; set; }
            public DateTime CreatedAt { get; set; }
            public string? AgencyId { get; set; }
            public string? AgencyName { get; set; }
            public string? LogoUrl { get; set; }
            public bool IsVerified { get; set; }
            public string? Location { get; set; }
            public int LikeCount { get; set; }
            public int CommentCount { get; set; }
            public bool IsLikedByMe { get; set; }

            [JsonPropertyName("commentsjson")]
            public List<CommentModel>? CommentsJson { get; set; }
        }

        private class PostJoinedRow
        {
            public long PostId { get; set; }
            public string? AgencyId { get; set; }
            public string? Location { get; set; }
            public string? Content { get; set; }
            public string? ImageUrl { get; set; }
            public DateTime CreatedAt { get; set; }
            public FeedAgencyNestedDto? Agencies { get; set; }
            public List<PostLikeDto>? Likes { get; set; }
            public List<PostCommentJoinedDto>? Comments { get; set; }
        }

        private class StoryJoinedRow
        {
            public long StoryId { get; set; }
            public string? AgencyId { get; set; }
            public string? MediaUrl { get; set; }
            public DateTime ExpiresAt { get; set; }
            public DateTime CreatedAt { get; set; }
            public FeedAgencyNestedDto? Agencies { get; set; }
        }

        private class FeedAgencyNestedDto
        {
            public string? AgencyName { get; set; }
            public string? LogoUrl { get; set; }
            public bool IsVerified { get; set; }
            public FeedCityNestedDto? Cities { get; set; }
        }

        private class FeedCityNestedDto
        {
            public string? CityName { get; set; }
        }

        private class PostLikeDto
        {
            public string? TouristId { get; set; }
        }

        private class PostCommentJoinedDto
        {
            public long CommentId { get; set; }
            public long PostId { get; set; }
            public string? TouristId { get; set; }
            public string? Content { get; set; }
            public DateTime CreatedAt { get; set; }
            public CommentTouristNestedDto? Tourists { get; set; }
        }

        private class CommentTouristNestedDto
        {
            public string? FullName { get; set; }
            public string? Username { get; set; }
            public string? ProfileImageUrl { get; set; }
        }

        private class InsertedCommentRow
        {
            public long CommentId { get; set; }
            public DateTime CreatedAt { get; set; }
        }
    }
}
