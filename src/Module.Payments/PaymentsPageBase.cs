using Microsoft.AspNetCore.Components;
using System.Globalization;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.Localization;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.WebApi.Modules.Payments.Client;

namespace soft.square.net.Module.Payments;

/// <summary>
/// What every page of this module shares: the API client on the host's "WebApi" HttpClient (the gateway, with the
/// access token), one-call-at-a-time state and readable error messages.
/// </summary>
public abstract class PaymentsPageBase : ComponentBase
{
    [Inject] protected IHttpClientFactory HttpClients { get; set; } = default!;
    [Inject] protected MudTailRuntime MudTail { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] protected IStringLocalizerFactory Texts { get; set; } = default!;

    private IStringLocalizer? _l;

    /// <summary>This module's texts: its embedded i18n/{culture}.json (ar.json, en.json). Keys are the English source texts.</summary>
    protected IStringLocalizer L => _l ??= Texts.Create(GetType());

    /// <summary>Right-to-left for Arabic (and other RTL cultures): the page container sets <c>dir</c> from this.</summary>
    protected string Dir => CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft ? "rtl" : "ltr";

    protected bool IsArabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    /// <summary>An amount for people: minor units to two decimals, the currency's Arabic or English name, Arabic-Indic digits in Arabic.</summary>
    protected string Money(long minor, string currency) => PaymentFormat.Money(minor, currency, IsArabic);

    /// <summary>Digits only (counts, dates) in the page's digit style.</summary>
    protected string Digits(string text) => PaymentFormat.Digits(text, IsArabic);

    /// <summary>The module's routes (/api/payments/...) reach the pool that runs the module through the gateway.</summary>
    protected PaymentsClient Api => new(HttpClients.CreateClient(HttpClientNames.WebApi));

    protected bool Busy { get; private set; }
    protected string? Error { get; set; }

    /// <summary>Runs one API call: busy flag, error message and toast, and <paramref name="then"/> when it succeeded.</summary>
    protected async Task<bool> RunAsync(Func<Task> call, Func<Task>? then = null, bool toast = true)
    {
        Busy = true;
        Error = null;
        StateHasChanged();
        try
        {
            await call();
        }
        catch (AccessTokenNotAvailableException ex)
        {
            ex.Redirect(); // the session ended: sign in again and come back
            return false;
        }
        catch (Exception ex)
        {
            Error = Describe(ex);
            if (toast) await MudTail.ToastAsync(Error, "error");
            return false;
        }
        finally
        {
            Busy = false;
            StateHasChanged();
        }

        if (then is not null) await then();
        StateHasChanged();
        return true;
    }

    /// <summary>
    /// A readable message. The texts are this module's own and the server's rule texts (translated when i18n has them);
    /// the status code goes last, in parentheses, so a right-to-left sentence is not split by a leading number.
    /// </summary>
    protected string Describe(Exception ex)
    {
        string Coded(int code, string text) => $"{L[text]} ({code})";
        return ex switch
        {
            PaymentsApiException { StatusCode: 400 } api when Mentions(api, "tenant") =>
                Coded(400, "No tenant. Payments belong to a tenant: sign in to one (your organisation) to use them."),
            PaymentsApiException { StatusCode: 401 } => Coded(401, "The gateway did not accept the access token. Sign in again."),
            PaymentsApiException { StatusCode: 403 } api =>
                Coded(403, ProblemDetail(api) ?? "Your account lacks the permission for this (payments.* in this tenant)."),
            PaymentsApiException { StatusCode: 404 } api => Coded(404, ProblemDetail(api) ?? "Not found."),
            PaymentsApiException { StatusCode: 409 } api => Coded(409, ProblemDetail(api) ?? "Someone changed it meanwhile. Reload and try again."),
            PaymentsApiException api => $"{L[ProblemDetail(api) ?? FirstLine(api.Response) ?? FirstLine(api.Message) ?? ""]} ({api.StatusCode})",
            HttpRequestException http => $"{L["The gateway is not reachable"]} ({http.Message})",
            _ => ex.Message,
        };
    }

    /// <summary>The method's name for people.</summary>
    protected string MethodName(string method) => method switch
    {
        "card" => L["Credit or debit card"],
        "meeza" => L["Meeza"],
        "fawry" => L["Fawry (pay at an outlet)"],
        "paypal" => L["PayPal"],
        "bank" => L["Online bank payment"],
        _ => method
    };

    /// <summary>The state of an attempt or a refund for people.</summary>
    protected string StepState(string state) => state switch
    {
        "Started" => L["Started"],
        "Succeeded" => L["Succeeded"],
        "Failed" => L["Failed"],
        "Abandoned" => L["Abandoned"],
        "Requested" => L["Waiting for approval"],
        "Completed" => L["Completed"],
        _ => state
    };

    /// <summary>The "detail" (else "title") of a problem-details response body, if it is one.</summary>
    private static string? ProblemDetail(PaymentsApiException api)
    {
        if (string.IsNullOrWhiteSpace(api.Response) || !api.Response.TrimStart().StartsWith('{')) return null;
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(api.Response);
            foreach (var name in new[] { "detail", "title" })
                if (json.RootElement.TryGetProperty(name, out var value) && value.GetString() is { Length: > 0 } text)
                    return text;
        }
        catch (System.Text.Json.JsonException) { }
        return null;
    }

    private static bool Mentions(PaymentsApiException api, string word) =>
        (api.Response ?? "").Contains(word, StringComparison.OrdinalIgnoreCase);

    private static string? FirstLine(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : text.Split('\n', 2)[0].Trim();

    protected string When(DateTimeOffset? at) => at is null ? "" : Digits(at.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
}
