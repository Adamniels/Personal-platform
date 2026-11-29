using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using DevFlow.Protocol;

namespace DevFlow.Machine;

/// <summary>What Dev flow answered a call, as the program acts on it.</summary>
internal enum AnswerKind
{
    /// <summary><c>200</c>: its answer, in <see cref="Answer.Body"/>.</summary>
    Answered,

    /// <summary><c>401</c>: the code, or the machine's key, is not one Dev flow has.</summary>
    Refused,

    /// <summary><c>422</c>: something the program sent breaks a rule, in
    /// <see cref="Answer.Detail"/>.</summary>
    Invalid,

    /// <summary>No answer, a timeout or a <c>5xx</c>: Dev flow is away.</summary>
    Away,

    /// <summary>Any other answer, which this program does not know.</summary>
    Unexpected,
}

/// <summary>An answer, with what the log says of it, and its body when it is a <c>200</c>.</summary>
internal sealed record Answer(AnswerKind Kind, string Detail, JsonElement Body = default)
{
    /// <summary>The body as <typeparamref name="T"/>, in the machine API's JSON.</summary>
    public T Read<T>() => Body.Deserialize<T>(WorkerApi.Json) ?? throw new JsonException($"Dev flow answered {typeof(T).Name} as null");
}

/// <summary>
/// The program's calls to Dev flow, at <see cref="MachineApi"/>'s paths, over one
/// <see cref="HttpClient"/> that carries the machine's key once it has one. Never throws for Dev
/// flow being away: every failure to reach it is an <see cref="AnswerKind.Away"/>, so the caller
/// decides what follows. Only stopping, through the token, ends a call with an exception.
/// </summary>
internal sealed class MachineClient(HttpClient http)
{
    /// <summary>How long one call may take before Dev flow counts as away.</summary>
    public static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);

    /// <summary>A client for Dev flow at <paramref name="address"/>, with <paramref name="key"/> as
    /// <c>Authorization: Bearer</c> when there is one, over <paramref name="handler"/> when a test
    /// gives one.</summary>
    public static HttpClient CreateHttpClient(Uri address, string? key, HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        var client = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        client.BaseAddress = address;
        client.Timeout = CallTimeout;
        if (key is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        return client;
    }

    /// <summary>Trades the code for the machine's key, answered as an <see cref="EnrollAnswer"/>.</summary>
    public Task<Answer> Enroll(EnrollRequest request, CancellationToken stopping) =>
        Post(MachineApi.EnrollPath, request, stopping);

    /// <summary>Says what the machine is and what Docker does, answered as a
    /// <see cref="MachineHelloAnswer"/>.</summary>
    public Task<Answer> Hello(MachineHelloRequest request, CancellationToken stopping) =>
        Post(MachineApi.HelloPath, request, stopping);

    /// <summary>Reports the containers of the program's own, answered as a
    /// <see cref="MachineSyncAnswer"/>.</summary>
    public Task<Answer> Sync(MachineSyncRequest request, CancellationToken stopping) =>
        Post(MachineApi.SyncPath, request, stopping);

    private async Task<Answer> Post<T>(string path, T body, CancellationToken stopping)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(path, body, WorkerApi.Json, stopping);
            var status = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
            switch (response.StatusCode)
            {
                case HttpStatusCode.OK:
                    using (var answer = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(stopping), cancellationToken: stopping))
                    {
                        return new Answer(AnswerKind.Answered, status, answer.RootElement.Clone());
                    }

                case HttpStatusCode.Unauthorized:
                    return new Answer(AnswerKind.Refused, status);
                case HttpStatusCode.UnprocessableEntity:
                    return new Answer(AnswerKind.Invalid, $"{status}: {await Detail(response, stopping)}");
                case >= HttpStatusCode.InternalServerError:
                    return new Answer(AnswerKind.Away, $"Dev flow answered {status}");
                default:
                    return new Answer(AnswerKind.Unexpected, $"Dev flow answered {status}, which this program does not know");
            }
        }
        catch (HttpRequestException e)
        {
            return new Answer(AnswerKind.Away, $"Dev flow could not be reached ({e.HttpRequestError})");
        }
        catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
        {
            return new Answer(AnswerKind.Away, $"Dev flow did not answer in time ({CallTimeout.TotalSeconds:0} seconds)");
        }
        catch (JsonException)
        {
            return new Answer(AnswerKind.Unexpected, "Dev flow answered 200 with a body that is not JSON");
        }
    }

    /// <summary>What a <c>422</c> says is wrong: its problem's errors, each field and its message.</summary>
    private static async Task<string> Detail(HttpResponseMessage response, CancellationToken stopping)
    {
        try
        {
            using var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(stopping), cancellationToken: stopping);
            if (problem.RootElement.ValueKind == JsonValueKind.Object
                && problem.RootElement.TryGetProperty("errors", out var errors)
                && errors.ValueKind == JsonValueKind.Object)
            {
                return string.Join("; ", errors.EnumerateObject().Select(field =>
                    field.Value.ValueKind == JsonValueKind.Array
                        ? $"{field.Name}: {string.Join(", ", field.Value.EnumerateArray().Select(message => message.ToString()))}"
                        : $"{field.Name}: {field.Value}"));
            }
        }
        catch (JsonException)
        {
            // No problem body; the status says enough.
        }

        return "the request breaks a rule";
    }
}