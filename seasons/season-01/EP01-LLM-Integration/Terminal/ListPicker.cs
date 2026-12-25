using Spectre.Console;
using Spectre.Console.Rendering;

/// <summary>Liste seçimi için giriş/çıkış ve canlı çizim döngüsü.</summary>
internal static class ListPicker
{
    public static async Task<CatalogModel?> SelectModelAsync(
        IAnsiConsole console, IReadOnlyList<CatalogModel> models, CatalogModel? current, CancellationToken cancellationToken,
        string? escape = null)
    {
        ListPresentation presentation = CatalogListEntries.Model(models);
        if (escape is not null)
        {
            presentation = presentation with { Labels = presentation.Labels with { Escape = escape } };
        }

        int index = await SelectAsync(console, null, presentation, IndexOf(models, current), cancellationToken);
        return index < 0 ? null : models[index];
    }

    public static async Task<ProviderGroup?> SelectProviderAsync(
        IAnsiConsole console, IRenderable header, IReadOnlyList<ProviderGroup> providers,
        ProviderGroup? current, CancellationToken cancellationToken)
    {
        ListPresentation presentation = CatalogListEntries.Provider(providers);
        int index = await SelectAsync(console, header, presentation, IndexOf(providers, current), cancellationToken);
        return index < 0 ? null : providers[index];
    }

    public static async Task<PrecisionOption?> SelectPrecisionAsync(
        IAnsiConsole console, IRenderable header, IReadOnlyList<PrecisionOption> options,
        PrecisionOption? current, CancellationToken cancellationToken)
    {
        ListPresentation presentation = CatalogListEntries.Precision(options);
        int index = await SelectAsync(console, header, presentation, IndexOf(options, current), cancellationToken);
        return index < 0 ? null : options[index];
    }

    public static async Task<ProviderEndpoint?> SelectEndpointAsync(
        IAnsiConsole console, IRenderable header, IReadOnlyList<ProviderEndpoint> endpoints,
        ProviderEndpoint? current, CancellationToken cancellationToken, IRenderable? guide = null)
    {
        ListPresentation presentation = CatalogListEntries.Endpoint(endpoints);
        int index = await SelectAsync(console, header, presentation, IndexOf(endpoints, current), cancellationToken, guide);
        return index < 0 ? null : endpoints[index];
    }

    /// <summary>Ayrı bir ekranda başlık ve kısa seçenek listesi gösterir; seçim yapılınca liste silinir.</summary>
    /// <param name="escape">Esc tuşunun döndürdüğü seçenek.</param>
    /// <param name="start">Menünün başlangıç seçeneği.</param>
    /// <param name="details">F1 ile açılıp kapanan ikincil bilgiler.</param>
    /// <param name="newScreen">false ise açılış ekranının altına, temizlemeden ve kompakt kimliksiz çizilir.</param>
    /// <returns>Seçilen seçeneğin sırası.</returns>
    public static async Task<int> MenuAsync(
        IAnsiConsole console, IRenderable header, IReadOnlyList<string> options, int escape,
        CancellationToken cancellationToken, int start = 0, IRenderable? details = null, bool newScreen = true,
        IRenderable? note = null)
    {
        int cursor = start;
        bool expanded = false;
        bool branded = newScreen; // Ekran temizlenirse açılış logosu kaybolur; yerine kompakt kimlik çizilir.
        IRenderable View() => ListRenderer.RenderMenu(
            console, header, options, escape, cursor, branded, details is not null, expanded ? details : null, note);

        if (newScreen)
        {
            TerminalUi.NewScreen(console);
        }

        (int Width, int Height) size = Size(console);
        await console.Live(View()).AutoClear(true).Overflow(VerticalOverflow.Visible).StartAsync(async context =>
        {
            context.Refresh();

            while (true)
            {
                ConsoleKeyInfo key = await ReadKeyAsync(console, cancellationToken);
                bool toggled = false;
                switch (key.Key)
                {
                    case ConsoleKey.Enter:
                        return;
                    case ConsoleKey.Escape:
                        cursor = escape;
                        return;
                    case ConsoleKey.UpArrow:
                        cursor = (cursor + options.Count - 1) % options.Count;
                        break;
                    case ConsoleKey.DownArrow:
                        cursor = (cursor + 1) % options.Count;
                        break;
                    case ConsoleKey.F1 when details is not null:
                        expanded = !expanded;
                        toggled = true;
                        break;
                }

                branded |= toggled || size != Size(console);
                Redraw(console, context, View(), ref size, toggled);
            }
        });

        return cursor;
    }

    private static async Task<int> SelectAsync(
        IAnsiConsole console, IRenderable? header, ListPresentation presentation,
        int start, CancellationToken cancellationToken, IRenderable? guide = null)
    {
        if (presentation.Entries.Count == 0)
        {
            return -1;
        }

        var state = new ListSelectionState(presentation.Entries, start);
        var renderer = new ListRenderer(presentation.Entries);
        IRenderable View() => renderer.Render(console, header, presentation.Labels, state, guide);
        TerminalUi.NewScreen(console);
        (int Width, int Height) size = Size(console);
        await console.Live(View()).AutoClear(true).Overflow(VerticalOverflow.Visible).StartAsync(async context =>
        {
            context.Refresh();
            while (true)
            {
                if (state.HandleKey(await ReadKeyAsync(console, cancellationToken)))
                {
                    return;
                }

                Redraw(console, context, View(), ref size, false);
            }
        });

        return state.Result;
    }

    private static (int Width, int Height) Size(IAnsiConsole console) => (console.Profile.Width, console.Profile.Height);

    // Ekran yalnız pencere boyutu değiştiğinde veya ayrıntı açılıp kapandığında temizlenir;
    // olağan tuş hareketleri yerinde çizilir (pencereye sığmayan görünümü Spectre kendisi yeniler).
    private static void Redraw(
        IAnsiConsole console, LiveDisplayContext context, IRenderable view, ref (int Width, int Height) size, bool toggled)
    {
        if (toggled || size != Size(console))
        {
            size = Size(console);
            TerminalUi.NewScreen(console);
        }

        context.UpdateTarget(view);
        context.Refresh();
    }

    private static async Task<ConsoleKeyInfo> ReadKeyAsync(IAnsiConsole console, CancellationToken cancellationToken)
    {
        while (true)
        {
            ConsoleKeyInfo? key = await console.Input.ReadKeyAsync(true, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (key is { } read)
            {
                return read;
            }
        }
    }

    /// <summary>Önceki seçimin sırası; yoksa ilk satır.</summary>
    private static int IndexOf<T>(IReadOnlyList<T> items, T? current)
        where T : class =>
        Enumerable.Range(0, items.Count).FirstOrDefault(index => items[index].Equals(current));
}
