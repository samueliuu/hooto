using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;

namespace Hooto.Input;

internal sealed class HexClient : IHexClient
{
    private const int ProtocolVersion = 6;
    private const int RequestTimeoutMilliseconds = 800;

    private static readonly byte[] StatusPayload = JsonSerializer.SerializeToUtf8Bytes(
        new { version = ProtocolVersion, command = "status" });
    private static readonly byte[] StopPayload = JsonSerializer.SerializeToUtf8Bytes(
        new { version = ProtocolVersion, command = "dictation", action = "stop" });
    private static readonly byte[] CancelPayload = JsonSerializer.SerializeToUtf8Bytes(
        new { version = ProtocolVersion, command = "dictation", action = "cancel" });

    private static readonly HttpClient SharedHttp = new(new HttpClientHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false,
    })
    {
        Timeout = TimeSpan.FromMilliseconds(RequestTimeoutMilliseconds),
    };

    private readonly HttpClient _http;
    private readonly Uri _controlUri;
    private readonly string _token;

    internal HexClient(HttpClient http, int port, string token)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);

        _http = http;
        _controlUri = new Uri($"http://127.0.0.1:{port}/control");
        _token = token;
    }

    internal static HexClient Connect()
    {
        string directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "hex");

        using JsonDocument discovery = JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(directory, "local-api.json")));
        JsonElement api = discovery.RootElement;

        int pid = api.GetProperty("pid").GetInt32();
        using (Process process = Process.GetProcessById(pid))
        {
            if (!process.ProcessName.Equals("hex", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Hex 进程不匹配");
        }

        JsonElement apiVersion = api.GetProperty("apiVersion");
        if (apiVersion.ValueKind != JsonValueKind.String || apiVersion.GetString() != "2")
            throw new InvalidOperationException("Hex 接口版本不匹配");

        string token = api.GetProperty("token").GetString()
            ?? throw new InvalidDataException("Hex 令牌缺失");
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidDataException("Hex 令牌为空");
        int port = api.GetProperty("port").GetInt32();

        using (JsonDocument settings = JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(directory, "settings.json"))))
        {
            JsonElement root = settings.RootElement;
            JsonElement keys = root.GetProperty("dictation_hotkey").GetProperty("keys");
            if (root.GetProperty("shortcut_mode").GetString() != "toggle" ||
                keys.ValueKind != JsonValueKind.Array ||
                keys.GetArrayLength() != 1 ||
                keys[0].GetProperty("modifier").GetString() != "option" ||
                keys[0].GetProperty("side").GetString() != "right")
                throw new InvalidOperationException("Hex 听写快捷键必须为右 Alt 切换");
        }

        return new HexClient(SharedHttp, port, token);
    }

    public async Task<CaptureState> ReadAsync(CancellationToken token)
    {
        JsonElement data = await RequestAsync(StatusPayload, token).ConfigureAwait(false);
        if (data.GetProperty("status").GetString() != "status")
            throw new InvalidDataException("Hex 状态回复无效");
        if (!data.GetProperty("listener").GetProperty("running").GetBoolean())
            throw new InvalidOperationException("Hex 未监听");
        JsonElement capture = data.GetProperty("capture");
        return capture.GetProperty("state").GetString() switch
        {
            "idle" when capture.GetProperty("pending_jobs").GetInt32() == 0 => CaptureState.Idle,
            "idle" or "transcribing" => CaptureState.Processing,
            "recording" => CaptureState.Recording,
            _ => throw new InvalidDataException("Hex 状态未知"),
        };
    }

    public async Task StopAsync(bool cancel, CancellationToken token)
    {
        JsonElement data = await RequestAsync(cancel ? CancelPayload : StopPayload, token).ConfigureAwait(false);
        if (data.GetProperty("status").GetString() != "done")
            throw new InvalidDataException("Hex 未完成听写指令");
    }

    private async Task<JsonElement> RequestAsync(byte[] body, CancellationToken token)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, _controlUri)
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new("application/json");
        request.Content.Headers.ContentLength = body.Length;
        request.Headers.Authorization = new("Bearer", _token);

        using HttpResponseMessage response = await _http.SendAsync(request, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        JsonElement data = await response.Content.ReadFromJsonAsync<JsonElement>(token).ConfigureAwait(false);
        JsonElement status = data.GetProperty("status");
        if (data.GetProperty("version").GetInt32() != ProtocolVersion ||
            status.ValueKind != JsonValueKind.String ||
            status.GetString() == "error")
            throw new InvalidDataException("Hex 响应无效");
        return data;
    }
}
