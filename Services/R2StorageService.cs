using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using IServices;
using Microsoft.Extensions.Configuration;

namespace Services
{
    public class R2StorageService : IR2StorageService
    {
        private readonly IAmazonS3 _s3Client;
        private readonly string _bucketName;
        private readonly string _publicBaseUrl;

        public R2StorageService(IConfiguration config)
        {
            var accountId = config["CloudflareR2:AccountId"] ?? "";
            var accessKey = config["CloudflareR2:AccessKey"] ?? "";
            var secretKey = config["CloudflareR2:SecretKey"] ?? "";
            _bucketName = config["CloudflareR2:BucketName"] ?? "ecoconnect";
            _publicBaseUrl = (config["CloudflareR2:PublicBaseUrl"] ?? "").TrimEnd('/');

            var credentials = new BasicAWSCredentials(accessKey, secretKey);
            var s3Config = new AmazonS3Config
            {
                ServiceURL = $"https://{accountId}.r2.cloudflarestorage.com",
                ForcePathStyle = true
            };
            _s3Client = new AmazonS3Client(credentials, s3Config);
        }

        public async Task<string> UploadImageAsync(Stream fileStream, string fileName, string contentType, string folderPath)
        {
            var ext = Path.GetExtension(fileName)?.ToLowerInvariant();
            if (string.IsNullOrEmpty(ext)) ext = ".jpg";

            var key = $"{folderPath.Trim('/')}/{Guid.NewGuid():N}{ext}";

            using var ms = new MemoryStream();
            await fileStream.CopyToAsync(ms);
            ms.Position = 0;

            var putRequest = new PutObjectRequest
            {
                BucketName = _bucketName,
                Key = key,
                InputStream = ms,
                ContentType = string.IsNullOrWhiteSpace(contentType) ? "image/jpeg" : contentType,
                DisablePayloadSigning = true
            };

            await _s3Client.PutObjectAsync(putRequest);
            return $"{_publicBaseUrl}/{key}";
        }

        public async Task DeleteImageByUrlAsync(string imageUrl)
        {
            if (string.IsNullOrWhiteSpace(imageUrl) || !imageUrl.StartsWith(_publicBaseUrl))
                return;

            var key = imageUrl.Substring(_publicBaseUrl.Length).TrimStart('/');
            await _s3Client.DeleteObjectAsync(_bucketName, key);
        }
    }
}

