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

    /// <summary><c>409</c>: Dev flow will not, now, for the reason in <see cref="Answer.Detail"/>,
    /// its problem's detail.</summary>
    Conflict,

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

/// <summary>What fetching the base image's build context came to.</summary>
internal abstract record BaseContextAnswer
{
    private BaseContextAnswer()
    {
    }

    /// <summary>The context, the image Dev flow says it builds, from
    /// <see cref="MachineApi.BaseImageHeader"/>, and the SHA-256 it says it has, from its
    /// <c>ETag</c>, which the caller checks.</summary>
    public sealed record Found(ReadOnlyMemory<byte> Context, string Image, string Sha256) : BaseContextAnswer;

    /// <summary>Dev flow has none, <c>404</c>, as on the dev stack, whose base image is built where
    /// it runs.</summary>
    public sealed record NotPacked(string Detail) : BaseContextAnswer;

    /// <summary>None now, for a reason that passes by itself, such as Dev flow away, or an answer
    /// this program cannot read.</summary>
    public sealed record NotNow(string Detail) : BaseContextAnswer;
}

/// <summary>What downloading the program came to.</summary>
internal abstract record ProgramDownload
{
    private ProgramDownload()
    {
    }

    /// <summary>Written whole to the file given: the SHA-256 Dev flow sent in
    /// <see cref="MachineApi.ProgramSha256Header"/>, and the one of what was read, both lowercase
    /// hex, which the caller compares.</summary>
    public sealed record Written(string Sent, string Read) : ProgramDownload;

    /// <summary>Not downloaded, for the reason given; the file may hold part of it.</summary>
    public sealed record Failed(string Problem) : ProgramDownload;
}

/// <summary>Where the program gets the base image's build context when the machine lacks the
/// base image: Dev flow's <see cref="MachineApi.BaseContextPath"/>, through
/// <see cref="MachineClient"/>.</summary>
internal interface IBaseContexts
{
    /// <summary>The base image's build context, with the machine's key. Never throws for Dev flow
    /// being away.</summary>
    Task<BaseContextAnswer> BaseContext(CancellationToken cancellationToken);
}

/// <summary>
/// The program's calls to Dev flow, at <see cref="MachineApi"/>'s paths, over one
/// <see cref="HttpClient"/> that carries the machine's key once it has one. Never throws for Dev
/// flow being away: every failure to reach it is an <see cref="AnswerKind.Away"/>, so the caller
/// decides what follows. Only stopping, through the token, ends a call with an exception.
/// </summary>
internal sealed class MachineClient(HttpClient http) : ISlotKeys, IBaseContexts, ITrialReports
{
    /// <summary>How long one call may take before Dev flow counts as away.</summary>
    public static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The most of a base context the program reads: the worker's sources gzipped are well
    /// under a megabyte, so anything near this is not one.</summary>
    public const int MostBaseContext = 64 * 1024 * 1024;

    /// <summary>The most of a program the program downloads to update itself: a self-contained
    /// program is about 80 MB, so anything near this is not one, and the disk is not filled.</summary>
    public const long MostProgram = 512L * 1024 * 1024;

    /// <summary>How long downloading the program may take, its body included, which
    /// <see cref="CallTimeout"/> does not cover once the headers are read.</summary>
    public static readonly TimeSpan DownloadLimit = TimeSpan.FromMinutes(10);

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

    /// <summary>The Tailscale key for the node beside the copy on the try slot
    /// <paramref name="slotId"/>, answered as a <see cref="TailscaleKeyAnswer"/>; no key given is
    /// <c>409</c>, and a slot with no copy to start <c>404</c>, both <see cref="AnswerKind.Unexpected"/>.</summary>
    public Task<Answer> TailscaleKey(Guid slotId, CancellationToken cancellationToken) =>
        Post<object?>(MachineApi.SlotTailscalePath(slotId), null, cancellationToken);

    /// <summary>Reports that the node beside the copy <paramref name="copyId"/> failed, at
    /// <see cref="MachineApi.CopyNodeFailedPath"/>, for <paramref name="reason"/>.</summary>
    public Task<Answer> CopyNodeFailed(Guid copyId, string reason, CancellationToken cancellationToken) =>
        Post(MachineApi.CopyNodeFailedPath(copyId), new CopyNodeFailedRequest(reason), cancellationToken);

    /// <summary>
    /// The project's recipe, fetched with <paramref name="key"/>, a slot's key, in place of the
    /// machine's, since the recipe route is the worker's: its text and the version in its
    /// <see cref="WorkerApi.RecipeVersionHeader"/>, a commit id. Never throws for Dev flow being
    /// away.
    /// </summary>
    public async Task<RecipeAnswer> Recipe(string key, CancellationToken stopping, string? commit = null)
    {
        // A trial's worker is built from the recipe at its trial's commit, which the route reads
        // at that commit and records as no version of the project's.
        using var request = new HttpRequestMessage(HttpMethod.Get, commit is null ? WorkerApi.RecipePath : WorkerApi.RecipeAt(commit));
        // A header on the request is sent instead of the client's own, the machine's key.
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return await FetchRecipe(request, "Dev flow refused the slot's key, replaced since; it is started again with a new one.", stopping);
    }

    /// <summary>Reports that the image of the trial <paramref name="trialId"/> failed to build, at
    /// <see cref="MachineApi.TrialBuildFailedPath"/>, with the build's last lines. Never throws for
    /// Dev flow being away.</summary>
    public Task<Answer> TrialBuildFailed(Guid trialId, string output, CancellationToken cancellationToken) =>
        Post(MachineApi.TrialBuildFailedPath(trialId), new TrialBuildFailedRequest(output), cancellationToken);

    /// <summary>Reports that the image of the copy <paramref name="copyId"/> failed to build, at
    /// <see cref="MachineApi.CopyBuildFailedPath"/>, with the build's last lines, as a trial's is.</summary>
    public Task<Answer> CopyBuildFailed(Guid copyId, string output, CancellationToken cancellationToken) =>
        Post(MachineApi.CopyBuildFailedPath(copyId), new TrialBuildFailedRequest(output), cancellationToken);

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

    public async Task<BaseContextAnswer> BaseContext(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync(MachineApi.BaseContextPath, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var status = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
            switch (response.StatusCode)
            {
                case HttpStatusCode.OK:
                    var image = response.Headers.TryGetValues(MachineApi.BaseImageHeader, out var images) ? images.FirstOrDefault() : null;
                    var tag = response.Headers.ETag?.Tag is { Length: 66 } quoted ? quoted[1..^1] : null;
                    if (string.IsNullOrEmpty(image) || tag is null || !tag.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f'))
                    {
                        return new BaseContextAnswer.NotNow($"Dev flow answered the base context without the image in {MachineApi.BaseImageHeader} or its SHA-256 as its ETag");
                    }

                    if (response.Content.Headers.ContentLength > MostBaseContext)
                    {
                        return new BaseContextAnswer.NotNow($"Dev flow answered a base context of {response.Content.Headers.ContentLength} bytes, more than {MostBaseContext}");
                    }

                    using (var body = await response.Content.ReadAsStreamAsync(cancellationToken))
                    {
                        using var read = new MemoryStream();
                        var buffer = new byte[81920];
                        int count;
                        while ((count = await body.ReadAsync(buffer, cancellationToken)) > 0)
                        {
                            if (read.Length + count > MostBaseContext)
                            {
                                return new BaseContextAnswer.NotNow($"Dev flow answered a base context of more than {MostBaseContext} bytes");
                            }

                            read.Write(buffer, 0, count);
                        }

                        return new BaseContextAnswer.Found(read.ToArray(), image, tag);
                    }

                case HttpStatusCode.NotFound:
                    return new BaseContextAnswer.NotPacked(await ProblemDetail(response, cancellationToken) ?? "Dev flow answered 404");
                default:
                    return new BaseContextAnswer.NotNow($"Dev flow answered {status} for the base context");
            }
        }
        catch (HttpRequestException e)
        {
            return new BaseContextAnswer.NotNow($"Dev flow could not be reached for the base context ({e.HttpRequestError})");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new BaseContextAnswer.NotNow($"Dev flow did not answer the base context in time ({CallTimeout.TotalSeconds:0} seconds)");
        }
    }

    /// <summary>
    /// Downloads the program for <paramref name="runtime"/>, <see cref="MachineApi.ProgramPath"/>,
    /// into <paramref name="path"/>, a new file of mode 700, hashing what it writes, in at most
    /// <see cref="DownloadLimit"/> and <see cref="MostProgram"/> bytes. Never throws for Dev flow
    /// being away; a file it cannot write throws, for the caller to report.
    /// </summary>
    public async Task<ProgramDownload> DownloadProgram(string runtime, string path, CancellationToken stopping)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        limit.CancelAfter(DownloadLimit);
        try
        {
            using var response = await http.GetAsync(MachineApi.ProgramPath(runtime), HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                var status = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
                return new ProgramDownload.Failed($"Dev flow answered {status} for the program for {runtime}{(await ProblemDetail(response, limit.Token) is { } detail ? $": {detail}" : "")}.");
            }

            var sent = response.Headers.TryGetValues(MachineApi.ProgramSha256Header, out var values) ? values.FirstOrDefault() : null;
            if (sent is not { Length: 64 } || !sent.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f'))
            {
                return new ProgramDownload.Failed($"Dev flow answered the program for {runtime} without its SHA-256 in {MachineApi.ProgramSha256Header}.");
            }

            if (response.Content.Headers.ContentLength > MostProgram)
            {
                return new ProgramDownload.Failed($"Dev flow answered a program of {response.Content.Headers.ContentLength} bytes, more than {MostProgram}.");
            }

            using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            await using (var body = await response.Content.ReadAsStreamAsync(limit.Token))
            await using (var file = new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            }))
            {
                var buffer = new byte[81920];
                long written = 0;
                int count;
                while ((count = await body.ReadAsync(buffer, limit.Token)) > 0)
                {
                    written += count;
                    if (written > MostProgram)
                    {
                        return new ProgramDownload.Failed($"Dev flow answered a program of more than {MostProgram} bytes.");
                    }

                    hash.AppendData(buffer, 0, count);
                    await file.WriteAsync(buffer.AsMemory(0, count), limit.Token);
                }

                await file.FlushAsync(limit.Token);
                file.Flush(flushToDisk: true);
            }

            return new ProgramDownload.Written(sent, Convert.ToHexStringLower(hash.GetHashAndReset()));
        }
        catch (HttpRequestException e)
        {
            return new ProgramDownload.Failed($"Dev flow could not be reached for the program ({e.HttpRequestError}).");
        }
        catch (HttpIOException e)
        {
            // The connection broke while the body was read.
            return new ProgramDownload.Failed($"The program's download broke off ({e.HttpRequestError}).");
        }
        catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
        {
            return new ProgramDownload.Failed($"Dev flow did not send the program in time ({DownloadLimit.TotalMinutes:0} minutes).");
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

                case HttpStatusCode.NoContent:
                    // Done, with nothing to read: a trial's build failure recorded.
                    return new Answer(AnswerKind.Answered, status);
                case HttpStatusCode.Unauthorized:
                    return new Answer(AnswerKind.Refused, status);
                case HttpStatusCode.UnprocessableEntity:
                    return new Answer(AnswerKind.Invalid, $"{status}: {await Detail(response, stopping)}");
                case HttpStatusCode.Conflict:
                    return new Answer(AnswerKind.Conflict, await Detail(response, stopping));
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

    /// <summary>What a <c>422</c> says is wrong: its problem's errors, each field and its message; or
    /// for any other problem, its detail.</summary>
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

            if (problem.RootElement.ValueKind == JsonValueKind.Object
                && problem.RootElement.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String
                && detail.GetString() is { Length: > 0 } said)
            {
                return said;
            }
        }
        catch (JsonException)
        {
            // No problem body; the status says enough.
        }

        return "the request breaks a rule";
    }
}