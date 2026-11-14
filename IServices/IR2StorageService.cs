namespace IServices
{
    public interface IR2StorageService
    {
        Task<string> UploadImageAsync(Stream fileStream, string fileName, string contentType, string folderPath);
        Task DeleteImageByUrlAsync(string imageUrl);
    }
}

