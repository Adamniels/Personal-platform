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

/// <summary>What fetching the recipe came to.</summary>
internal abstract record RecipeAnswer
{
    private RecipeAnswer()
    {
    }

    /// <summary>The recipe, and the version it was read at, from its header.</summary>
    public sealed record Found(string Recipe, string Version) : RecipeAnswer;

    /// <summary>Dev flow refused it, <c>404</c> for none or <c>422</c> for one it will not hand out,
    /// with its detail, for the owner to fix in the project.</summary>
    public sealed record Refused(string Detail) : RecipeAnswer;

    /// <summary>No recipe now, for a reason that passes by itself, such as Dev flow away, GitHub not
    /// answering or the slot's key replaced meanwhile.</summary>
    public sealed record NotNow(string Detail) : RecipeAnswer;
}

/// <summary>
/// The program's calls to Dev flow, at <see cref="MachineApi"/>'s paths, over one
/// <see cref="HttpClient"/> that carries the machine's key once it has one. Never throws for Dev
/// flow being away: every failure to reach it is an <see cref="AnswerKind.Away"/>, so the caller
/// decides what follows. Only stopping, through the token, ends a call with an exception.
/// </summary>
internal sealed class MachineClient(HttpClient http) : ISlotKeys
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

    /// <summary>A new key for the machine's slot <paramref name="slotId"/>, answered as a
    /// <see cref="SlotKeyAnswer"/>; a slot not wanted is <c>409</c> and one not the machine's
    /// <c>404</c>, both <see cref="AnswerKind.Unexpected"/>.</summary>
    public Task<Answer> NewKey(Guid slotId, CancellationToken cancellationToken) =>
        Post<object?>(MachineApi.SlotKeyPath(slotId), null, cancellationToken);

    /// <summary>
    /// The project's recipe, fetched with <paramref name="key"/>, a slot's key, in place of the
    /// machine's, since the recipe route is the worker's: its text and the version in its
    /// <see cref="WorkerApi.RecipeVersionHeader"/>, a commit id. Never throws for Dev flow being
    /// away.
    /// </summary>
    public async Task<RecipeAnswer> Recipe(string key, CancellationToken stopping)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, WorkerApi.RecipePath);
        // A header on the request is sent instead of the client's own, the machine's key.
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return await FetchRecipe(request, "Dev flow refused the slot's key, replaced since; it is started again with a new one.", stopping);
    }

    /// <summary>
    /// The recipe of the machine's worker slot <paramref name="slotId"/>, fetched with the
    /// machine's own key at <see cref="MachineApi.SlotRecipePath"/>, as <see cref="Recipe"/>
    /// answers it: to build a worker's new image while the slot's old worker still holds a run,
    /// which a new slot key would end. Never throws for Dev flow being away.
    /// </summary>
    public async Task<RecipeAnswer> SlotRecipe(Guid slotId, CancellationToken stopping)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, MachineApi.SlotRecipePath(slotId));
        return await FetchRecipe(request, "Dev flow refused the machine's key for the recipe.", stopping);
    }

    /// <summary>Sends <paramref name="request"/> for a recipe and reads what it answered, a
    /// <c>401</c> as <paramref name="refused"/>, which passes by itself.</summary>
    private async Task<RecipeAnswer> FetchRecipe(HttpRequestMessage request, string refused, CancellationToken stopping)
    {
        try
        {
            using var response = await http.SendAsync(request, stopping);
            var status = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
            switch (response.StatusCode)
            {
                case HttpStatusCode.OK:
                    var text = await response.Content.ReadAsStringAsync(stopping);
                    return response.Headers.TryGetValues(WorkerApi.RecipeVersionHeader, out var values)
                        && values.FirstOrDefault() is { } version && IsCommit(version)
                            ? new RecipeAnswer.Found(text, version)
                            : new RecipeAnswer.Refused($"Dev flow answered the recipe without its version in {WorkerApi.RecipeVersionHeader}.");
                case HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity:
                    return new RecipeAnswer.Refused(await ProblemDetail(response, stopping) ?? $"Dev flow refused the recipe ({status}).");
                case HttpStatusCode.Unauthorized:
                    return new RecipeAnswer.NotNow(refused);
                case >= HttpStatusCode.InternalServerError:
                    return new RecipeAnswer.NotNow($"Dev flow answered {status} for the recipe{(await ProblemDetail(response, stopping) is { } detail ? $": {detail}" : ".")}");
                default:
                    return new RecipeAnswer.NotNow($"Dev flow answered {status} for the recipe, which this program does not know.");
            }
        }
        catch (HttpRequestException e)
        {
            return new RecipeAnswer.NotNow($"Dev flow could not be reached for the recipe ({e.HttpRequestError}).");
        }
        catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
        {
            return new RecipeAnswer.NotNow($"Dev flow did not answer the recipe in time ({CallTimeout.TotalSeconds:0} seconds).");
        }
    }

    /// <summary>A commit id as Dev flow sends one: lowercase hex, at least 12 digits, at most 64.</summary>
    private static bool IsCommit(string version) =>
        version.Length is >= 12 and <= 64 && version.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

    /// <summary>A problem's <c>detail</c>, or its <c>title</c>; null when it has neither.</summary>
    private static async Task<string?> ProblemDetail(HttpResponseMessage response, CancellationToken stopping)
    {
        try
        {
            using var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(stopping), cancellationToken: stopping);
            foreach (var field in new[] { "detail", "title" })
            {
                if (problem.RootElement.ValueKind == JsonValueKind.Object
                    && problem.RootElement.TryGetProperty(field, out var value)
                    && value.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(value.GetString()))
                {
                    return value.GetString()!.Trim();
                }
            }
        }
        catch (JsonException)
        {
            // No problem body.
        }

        return null;
    }

    private async Task<Answer> Post<T>(string path, T body, CancellationToken stopping)
    {
        try
        {
            using var response = body is null
                ? await http.PostAsync(path, content: null, stopping)
                : await http.PostAsJsonAsync(path, body, WorkerApi.Json, stopping);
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