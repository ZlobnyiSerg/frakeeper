using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Frakeeper.Application;

namespace Frakeeper.Infrastructure.Storage;

public sealed class S3Options
{
    public string Endpoint { get; set; } = "";
    public string Region { get; set; } = "";
    public string Bucket { get; set; } = "";
    public string Prefix { get; set; } = "frakeeper";
    public string AccessKey { get; set; } = "";
    public string? SecretKey { get; set; }
    public string? SecretKeyFile { get; set; }
    public bool AllowHttp { get; set; }

    internal Uri Validate()
    {
        if (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri) || uri.AbsolutePath != "/" ||
            uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "" ||
            !(uri.Scheme == "https" || uri.Scheme == "http" && (uri.IsLoopback || AllowHttp)) ||
            !Regex.IsMatch(Region, @"\A[a-z0-9-]+\z") ||
            !Regex.IsMatch(Bucket, @"\A[a-z0-9][a-z0-9.-]{1,61}[a-z0-9]\z") ||
            Prefix.Length > 512 || Prefix.Split('/').Any(s => s is "" or "." or ".." || !Regex.IsMatch(s, @"\A[A-Za-z0-9._-]+\z")) ||
            string.IsNullOrWhiteSpace(AccessKey) || (SecretKey == null) == (SecretKeyFile == null))
            throw new InvalidOperationException("Set a valid S3 endpoint, region, bucket, prefix and credentials.");
        return uri;
    }
}

internal interface IObjectStore
{
    string? Id { get; }
    Task<bool> MatchesAsync(string store, string hash, long bytes, CancellationToken ct);
    Task UploadAsync(string store, string source, string hash, long bytes, CancellationToken ct);
    Task<FileStream> OpenAsync(string store, string hash, long bytes, CancellationToken ct);
    Task<bool> ExistsAsync(string store, string hash, long bytes, CancellationToken ct);
}

/// <summary>One private bucket per configuration. Only verified bytes leave the adapter.</summary>
internal sealed class S3ObjectStore : IObjectStore, IDisposable
{
    private readonly StorageLayout storage;
    private readonly AmazonS3Client? client;
    private readonly string bucket = "";
    private readonly string prefix = "";
    public string? Id { get; }

    public S3ObjectStore(StorageLayout storage)
    {
        this.storage = storage;
        if (storage.Options.S3 is not { } settings) return;
        var endpoint = settings.Validate();
        var secret = settings.SecretKey ?? File.ReadAllText(settings.SecretKeyFile!).TrimEnd('\r', '\n');
        if (string.IsNullOrWhiteSpace(secret)) throw new InvalidOperationException("Missing S3 secret key.");
        bucket = settings.Bucket;
        prefix = settings.Prefix;
        // A credential rotation is safe. A queued copy must never silently change destination.
        Id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{endpoint}{bucket}/{prefix}")));
        client = new AmazonS3Client(new BasicAWSCredentials(settings.AccessKey, secret), new AmazonS3Config
        {
            ServiceURL = endpoint.AbsoluteUri,
            AuthenticationRegion = settings.Region,
            ForcePathStyle = true,
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            MaxErrorRetry = 1
        });
    }

    private string Key(string hash)
    {
        if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigit)) throw new LibraryError("invalidMedia");
        return $"{prefix}/originals/{hash[..2]}/{hash}";
    }

    private async Task<T> RunAsync<T>(string store, Func<AmazonS3Client, Task<T>> action, CancellationToken ct)
    {
        if (client == null || Id != store) throw new LibraryError("objectStoreChanged", 409);
        try { return await action(client); }
        catch (AmazonS3Exception ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
        {
            throw new LibraryError("objectStoreDenied", 409);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is AmazonClientException or AmazonServiceException or HttpRequestException or IOException or OperationCanceledException)
        {
            throw new LibraryError("objectStoreOffline", 409);
        }
    }

    // HEAD is an availability hint for the detail view. It never authorizes a download or a duplicate.
    public Task<bool> ExistsAsync(string store, string hash, long bytes, CancellationToken ct) =>
        RunAsync(store, async s3 => (await s3.GetObjectMetadataAsync(bucket, Key(hash), ct)).ContentLength == bytes, ct);

    public Task<bool> MatchesAsync(string store, string hash, long bytes, CancellationToken ct) =>
        RunAsync(store, async s3 =>
        {
            try
            {
                using var result = await s3.GetObjectAsync(bucket, Key(hash), ct);
                if (result.ContentLength != bytes || await FileIntegrity.HashAsync(result.ResponseStream, ct) != hash)
                    throw new LibraryError("damaged", 409);
                return true;
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound && ex.ErrorCode != "NoSuchBucket")
            {
                return false;
            }
        }, ct);

    // Seekable scratch files support decoders and HTTP ranges without retaining a local original.
    private FileStream Scratch()
    {
        var folder = StorageLayout.Resolve(storage.Cache, "transfers");
        StorageLayout.CreatePrivate(folder);
        var path = StorageLayout.Resolve(folder, $"{Guid.NewGuid():N}.tmp");
        return new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete,
            128 * 1024, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
    }

    public Task<FileStream> OpenAsync(string store, string hash, long bytes, CancellationToken ct) =>
        RunAsync(store, async s3 =>
        {
            using var result = await s3.GetObjectAsync(bucket, Key(hash), ct);
            if (result.ContentLength != bytes) throw new LibraryError("damaged", 409);
            var output = Scratch();
            try
            {
                await result.ResponseStream.CopyToAsync(output, ct);
                output.Position = 0;
                if (output.Length != bytes || await FileIntegrity.HashAsync(output, ct) != hash)
                    throw new LibraryError("damaged", 409);
                output.Position = 0;
                return output;
            }
            catch
            {
                await output.DisposeAsync();
                throw;
            }
        }, ct);

    public async Task UploadAsync(string store, string source, string hash, long bytes, CancellationToken ct)
    {
        // Stage a stable input. A changing card must not poison an immutable key.
        await using var staged = Scratch();
        await using (var input = FileIntegrity.Open(source))
        {
            if (input.Length != bytes) throw new LibraryError("changed", 409);
            await input.CopyToAsync(staged, ct);
        }
        staged.Position = 0;
        if (staged.Length != bytes || await FileIntegrity.HashAsync(staged, ct) != hash)
            throw new LibraryError("changed", 409);
        staged.Position = 0;
        var key = Key(hash);
        await RunAsync(store, async s3 =>
        {
            try
            {
                if (bytes > 64L * 1024 * 1024) await UploadPartsAsync(s3, key, staged, ct);
                else await s3.PutObjectAsync(new PutObjectRequest
                {
                    BucketName = bucket, Key = key, InputStream = staged, AutoCloseStream = false,
                    UseChunkEncoding = false, IfNoneMatch = "*", ContentType = "application/octet-stream"
                }, ct);
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
            {
                // A concurrent writer won the reservation. The same read-back check is mandatory.
            }
            return true;
        }, ct);
        if (!await MatchesAsync(store, hash, bytes, ct)) throw new LibraryError("damaged", 409);
    }

    private async Task UploadPartsAsync(AmazonS3Client s3, string key, FileStream input, CancellationToken ct)
    {
        const int partSize = 16 * 1024 * 1024;
        if (input.Length > 10000L * partSize) throw new LibraryError("mediaLimit");
        var upload = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket, Key = key, ContentType = "application/octet-stream"
        }, ct);
        try
        {
            var parts = new List<PartETag>();
            var buffer = new byte[partSize];
            while (input.Position < input.Length)
            {
                var size = (int)Math.Min(partSize, input.Length - input.Position);
                await input.ReadExactlyAsync(buffer.AsMemory(0, size), ct);
                using var part = new MemoryStream(buffer, 0, size, false);
                var result = await s3.UploadPartAsync(new UploadPartRequest
                {
                    BucketName = bucket, Key = key, UploadId = upload.UploadId, PartNumber = parts.Count + 1,
                    InputStream = part, PartSize = size, UseChunkEncoding = false, IsLastPart = input.Position == input.Length
                }, ct);
                parts.Add(new PartETag(parts.Count + 1, result.ETag));
            }
            await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
            {
                BucketName = bucket, Key = key, UploadId = upload.UploadId, PartETags = parts, IfNoneMatch = "*"
            }, ct);
        }
        catch
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await s3.AbortMultipartUploadAsync(bucket, key, upload.UploadId, timeout.Token); }
            catch (Exception ex) when (ex is AmazonServiceException or HttpRequestException or OperationCanceledException) { }
            throw;
        }
    }

    public void Dispose() => client?.Dispose();
}
