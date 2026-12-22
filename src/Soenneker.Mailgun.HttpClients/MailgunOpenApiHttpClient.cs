using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Dtos.HttpClientOptions;
using Soenneker.Extensions.Configuration;
using Soenneker.Mailgun.HttpClients.Abstract;
using Soenneker.Utils.HttpClientCache.Abstract;

namespace Soenneker.Mailgun.HttpClients;

/// <inheritdoc cref="IMailgunOpenApiHttpClient" />
public sealed class MailgunOpenApiHttpClient : IMailgunOpenApiHttpClient
{
    private readonly IHttpClientCache _httpClientCache;
    private readonly IConfiguration _config;
    private string? _clientId;

    private static readonly Uri _prodBaseAddress = new("https://api.mailgun.net/");

    public MailgunOpenApiHttpClient(IHttpClientCache httpClientCache, IConfiguration config)
    {
        _httpClientCache = httpClientCache;
        _config = config;
    }

    public ValueTask<HttpClient> Get(CancellationToken cancellationToken = default)
    {
        return _httpClientCache.Get(Volatile.Read(ref _clientId) ?? InitializeCacheKey(), _config, static config =>
        {
            string? baseUrl = config["Mailgun:ClientBaseUrl"];
            var apiKey = config.GetStringStrict("Mailgun:ApiKey");
            string authHeaderName = config["Mailgun:AuthHeaderName"] ?? "Authorization";
            string? authHeaderValueTemplate = config["Mailgun:AuthHeaderValueTemplate"];
            string authHeaderValue = authHeaderValueTemplate is null
                ? CreateBasicHeader(apiKey)
                : authHeaderValueTemplate.Replace("{token}", apiKey, StringComparison.Ordinal);

            return new HttpClientOptions
            {
                BaseAddress = baseUrl is null ? _prodBaseAddress : new Uri(baseUrl),
                DefaultRequestHeaders = new Dictionary<string, string>
                {
                    {authHeaderName, authHeaderValue},
                }
            };
        }, cancellationToken);
    }

    private static string CreateBasicHeader(string apiKey)
    {
        const string prefix = "Basic ";
        int byteCount = checked(Encoding.UTF8.GetByteCount(apiKey) + 4);
        int length = checked(prefix.Length + (byteCount + 2) / 3 * 4);
        return string.Create(length, (apiKey, byteCount), static (destination, state) =>
        {
            prefix.AsSpan().CopyTo(destination);
            Span<byte> bytes = state.byteCount <= 256 ? stackalloc byte[state.byteCount] : new byte[state.byteCount];
            try
            {
                "api:"u8.CopyTo(bytes);
                Encoding.UTF8.GetBytes(state.apiKey, bytes[4..]);
                Convert.TryToBase64Chars(bytes, destination[prefix.Length..], out _);
            }
            finally
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
            }
        });
    }

    private string InitializeCacheKey()
    {
        Span<byte> bytes = stackalloc byte[16];
        Guid.NewGuid().TryWriteBytes(bytes);
        string key = System.Buffers.Text.Base64Url.EncodeToString(bytes);
        return Interlocked.CompareExchange(ref _clientId, key, null) ?? key;
    }

    public void Dispose()
    {
        if (Volatile.Read(ref _clientId) is { } key)
            _httpClientCache.RemoveSync(key);
    }

    public ValueTask DisposeAsync()
    {
        return Volatile.Read(ref _clientId) is { } key ? _httpClientCache.Remove(key) : default;
    }
}
