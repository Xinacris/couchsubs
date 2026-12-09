// SPDX-License-Identifier: AGPL-3.0-only

using CouchSubs.Shell;

namespace CouchSubs.Linux.Xbox;

/// <summary>
/// Panelin Xbox uçları: konsol türü, Microsoft cihaz kodu girişi, Xbox listesi ve seçimi. Windows'taki XboxLoginStep ve
/// XboxConsoleStep'in karşılığı; metinler aynı anahtarlarla ortak çeviri dosyasından gelir (Program.Text). Yalnız UI
/// iş parçacığında kullanılır.
/// </summary>
internal sealed class XboxPanel(AppController owner)
{
    private readonly AppController controller = owner;
    private sealed record KindRequest(string Kind);
    private sealed record SelectRequest(string Id);

    private XboxLoginChallenge? challenge;
    private bool waiting;
    private string? status;
    private string? error;
    private IReadOnlyList<XboxConsole> consoles = [];
    private string? consolesStatus;

    public static void Map(WebApplication app, XboxPanel xbox, UiThread ui)
    {
        app.MapPost("/api/console-kind", (KindRequest body) => Panel.Act(ui, () => xbox.ChooseKind(body.Kind)));
        app.MapPost("/api/xbox/login", () => Panel.Act(ui, xbox.BeginLoginAsync));
        app.MapPost("/api/xbox/consoles", () => Panel.Act(ui, xbox.DiscoverAsync));
        app.MapPost("/api/xbox/select", (SelectRequest body) => Panel.Act(ui, () => xbox.Select(body.Id)));
        app.MapPost("/api/xbox/link", () => Panel.Act(ui, xbox.controller.LinkXbox));
        app.MapPost("/api/xbox/signout", () => Panel.Act(ui, xbox.SignOut));
    }

    /// <summary>Kurulumun başında seçim (SelectConsoleKind), kurulumdan sonra değişiklik (ChangeConsoleKind).</summary>
    private void ChooseKind(string kind)
    {
        var chosen = kind.Equals("Xbox", StringComparison.OrdinalIgnoreCase) ? GameConsoleKind.Xbox : GameConsoleKind.PlayStation;
        if (chosen == GameConsoleKind.Xbox && !controller.XboxAvailable)
            throw new InvalidOperationException(Program.Text["Xbox streaming isn't available in this version."]);
        if (controller.Step == OnboardingStep.Welcome) controller.SelectConsoleKind(chosen);
        else controller.ChangeConsoleKind(chosen);
    }

    /// <summary>
    /// Microsoft cihaz kodu: kod ve adres panelde gösterilir (sunucuda tarayıcı yok, kod panelden kopyalanır). Giriş
    /// arka planda beklenir (köprü 16 dk'ya kadar yoklar); panel durumu yoklar.
    /// </summary>
    private async Task BeginLoginAsync()
    {
        if (waiting) return;
        error = null;
        status = Program.Text["Opening the Microsoft sign-in page…"];
        challenge = await controller.BeginXboxLoginAsync();
        waiting = true;
        status = Program.Text["Waiting for the sign-in to finish…"];
        _ = CompleteLoginAsync();
    }

    private async Task CompleteLoginAsync()
    {
        try
        {
            await controller.CompleteXboxLoginAsync();
            status = Program.Text["Microsoft sign-in is done. You can continue."];
        }
        catch (Exception failure)
        {
            error = failure.Message;
            status = Program.Text["Sign-in did not finish. You can try again."];
            Log.Write("xbox", $"Microsoft girişi bitmedi: {failure.Message}");
        }
        finally
        {
            waiting = false;
            challenge = null;
        }
    }

    private async Task DiscoverAsync()
    {
        consolesStatus = Program.Text["Searching for Xbox consoles…"];
        try
        {
            consoles = await controller.DiscoverXboxConsolesAsync();
            consolesStatus = consoles.Count == 0 ? Program.Text["No home console found for this Microsoft account."] : Program.Text["Choose the console to use:"];
        }
        catch
        {
            consolesStatus = Program.Text["Couldn't get the consoles."];
            throw;
        }
    }

    private void Select(string id)
    {
        var chosen = consoles.FirstOrDefault(item => item.Id == id)
                     ?? throw new InvalidOperationException(Program.Text["Couldn't get the consoles."]);
        controller.SelectXboxConsole(chosen);
    }

    private void SignOut()
    {
        controller.SignOutXbox();
        challenge = null;
        status = null;
        error = null;
        consoles = [];
        consolesStatus = null;
    }

    /// <summary>Panelin durumuna giren Xbox kısmı. Jeton panele hiç gönderilmez.</summary>
    public object State() => new
    {
        available = controller.XboxAvailable,
        kind = controller.ConsoleKind.ToString(),
        isXbox = controller.IsXbox,
        hasAccount = controller.HasXboxAccount,
        needsLink = controller.NeedsXboxLink,
        linkTitle = controller.XboxLinkTitle,
        selected = controller.SelectedXboxConsole is { } selected ? new { selected.Id, selected.Name, selected.Model } : null,
        login = challenge is { } current ? new { code = current.Code, url = current.Url.AbsoluteUri, expiresIn = current.ExpiresIn } : null,
        waiting,
        status,
        error,
        consoles = consoles.Select(item => new
        {
            item.Id,
            item.Name,
            item.Model,
            item.StreamingEnabled,
            note = item.StreamingEnabled ? null : Program.Text["Remote play is off"],
        }),
        consolesStatus,
        audio = LinuxXbox.Options.Audio.ToString().ToLowerInvariant(),
        resolution = $"{LinuxXbox.Options.StreamWidth}x{LinuxXbox.Options.StreamHeight}",
    };
}
