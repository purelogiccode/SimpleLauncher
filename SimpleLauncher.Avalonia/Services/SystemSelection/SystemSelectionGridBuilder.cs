using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SimpleLauncher.Avalonia.ViewModels;
using SimpleLauncher.Core.Services.Localization;

namespace SimpleLauncher.Avalonia.Services.SystemSelection;

/// <summary>
///     Builds the clickable system-selection grid cards (icon slot + name + context menu)
///     and decodes their icons off the UI thread in batches, replacing the synchronous
///     per-card icon population that delayed the first frame of the system selection screen.
/// </summary>
internal sealed class SystemSelectionGridBuilder
{
    // Decoded system icons keyed by path + decode width + last-write time. The system
    // grid is rebuilt after Edit/Delete and when returning to the selection screen;
    // re-decoding every icon each time made that rebuild needlessly slow.
    private static readonly ConcurrentDictionary<string, Bitmap> SystemIconCache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly LocalizationService _localization;
    private readonly ILogger _logger;

    public SystemSelectionGridBuilder(LocalizationService localization, ILogger logger)
    {
        _localization = localization;
        _logger = logger;
    }

    private sealed record SystemIconRequest(string Path, int DecodeWidth, double DisplayWidth,
        double DisplayHeight, Border Holder);

    /// <summary>
    ///     Populates <paramref name="container" /> with one card per sidebar system. Icon
    ///     decoding starts after the cards are on screen and applies results when their
    ///     slots are still in the visual tree.
    /// </summary>
    /// <param name="container">The wrap panel that hosts the system cards.</param>
    /// <param name="systems">The ordered sidebar system entries (name + resolved icon path).</param>
    /// <param name="systemImageSize">The configured system icon size setting.</param>
    /// <param name="selectSystemCard">Invoked when a card button is clicked.</param>
    /// <param name="selectSystemFromMenu">Invoked by the context menu "Select System" entry.</param>
    /// <param name="editSystem">Invoked by the context menu "Edit System" entry.</param>
    /// <param name="deleteSystem">Invoked by the context menu "Delete System" entry.</param>
    internal void Populate(
        WrapPanel container,
        IReadOnlyList<SidebarSystemItem> systems,
        int systemImageSize,
        Action<string> selectSystemCard,
        Action<string> selectSystemFromMenu,
        Action<string> editSystem,
        Action<string> deleteSystem)
    {
        container.Children.Clear();
        var populateStopwatch = Stopwatch.StartNew();

        // Icons are decoded off the UI thread in batches after the cards are on screen:
        // decoding 80+ system icons synchronously kept the whole grid blank for ~1 s
        // (and delayed the first frame far more than the WPF app, which caches its
        // BitmapImages). Each card is still created here so the system names appear
        // immediately and every icon slot keeps its final size (no layout shift).
        var iconRequests = new List<SystemIconRequest>();

        foreach (var sidebarItem in systems)
        {
            var systemName = sidebarItem.SystemName;
            var iconPath = sidebarItem.IconPath;

            var buttonContentPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            buttonContentPanel.Children.Add(CreateSystemIconSlot(iconPath, systemImageSize, iconRequests));

            buttonContentPanel.Children.Add(new TextBlock
            {
                Text = systemName,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                FontWeight = FontWeight.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = 12,
                MaxWidth = systemImageSize * 1.3 * 1.6,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 0)
            });
            ToolTip.SetTip(buttonContentPanel.Children[^1], systemName);

            var systemButton = new Button
            {
                Content = buttonContentPanel,
                Tag = systemName,
                Width = (systemImageSize * 1.3 * 1.6) + 20,
                Height = (systemImageSize * 1.3) + 40 + 20,
                Margin = new Thickness(5),
                Padding = new Thickness(5)
            };
            // Flat card: the grid creates every system at once, so the game card's
            // shadow/fade animation is skipped here to keep the first frame fast.
            systemButton.Classes.Add("system-card");
            systemButton.Click += (_, _) => selectSystemCard(systemName);

            // Accessibility parity with the WPF system grid: dynamic cards need an
            // accessible name/help text because their content is a panel, not literal text.
            AutomationProperties.SetName(systemButton, systemName);
            var selectHelpTemplate = _localization.GetString("SelectSystemButtonHelpText");
            if (string.Equals(selectHelpTemplate, "SelectSystemButtonHelpText", StringComparison.Ordinal))
                selectHelpTemplate = "Select {config.SystemName} system";
            AutomationProperties.SetHelpText(systemButton,
                LocalizationTemplate.ReplaceSystemName(selectHelpTemplate, systemName));

            // Right-click context menu (WPF parity: Select / Edit / Delete)
            var contextMenu = new ContextMenu();
            var selectItem = new MenuItem { Header = _localization.GetString("SelectSystem", "Select System") };
            selectItem.Click += (_, _) => selectSystemFromMenu(systemName);
            var editItem = new MenuItem { Header = _localization.GetString("EditSystem", "Edit System") };
            editItem.Click += (_, _) => editSystem(systemName);
            var deleteItem = new MenuItem { Header = _localization.GetString("DeleteSystem", "Delete System") };
            deleteItem.Click += (_, _) => deleteSystem(systemName);
            contextMenu.Items.Add(selectItem);
            contextMenu.Items.Add(editItem);
            contextMenu.Items.Add(deleteItem);
            systemButton.ContextMenu = contextMenu;
            // Avalonia Button handles pointer events internally which can prevent the automatic
            // ContextMenu opening on right-click. Explicitly open on right PointerPressed (WPF
            // shows the menu automatically via Button.ContextMenu).
            systemButton.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(systemButton).Properties.IsRightButtonPressed)
                {
                    contextMenu.Open(systemButton);
                    e.Handled = true;
                }
            };

            container.Children.Add(systemButton);
        }

        _logger.Debug("System selection cards built in {ElapsedMilliseconds} ms",
            populateStopwatch.ElapsedMilliseconds);

        // Decode the missing icons after the card grid is on screen. The fire-and-forget
        // task observes its own failures; each decoded icon is applied on the UI thread.
        if (iconRequests.Count > 0) _ = LoadSystemIconsAsync(iconRequests);
    }

    /// <summary>
    ///     Creates the fixed-size icon slot for a system card. A cached icon is applied
    ///     immediately; otherwise the fallback glyph is shown and the path is queued for
    ///     background decoding.
    /// </summary>
    private static Border CreateSystemIconSlot(string? iconPath, int systemImageSize,
        List<SystemIconRequest> requests)
    {
        var displayWidth = systemImageSize * 1.3 * 1.6;
        var displayHeight = systemImageSize * 1.3;

        var holder = new Border
        {
            Width = displayWidth,
            Height = displayHeight,
            Margin = new Thickness(5),
            Child = CreateSystemFallbackGlyph()
        };

        if (string.IsNullOrEmpty(iconPath) || !File.Exists(iconPath)) return holder;

        var decodeWidth = (int)displayWidth;
        if (SystemIconCache.TryGetValue(GetSystemIconCacheKey(iconPath, decodeWidth), out var cached))
        {
            holder.Child = CreateSystemIconImage(cached, displayWidth, displayHeight);
            return holder;
        }

        requests.Add(new SystemIconRequest(iconPath, decodeWidth, displayWidth, displayHeight, holder));
        return holder;
    }

    private static TextBlock CreateSystemFallbackGlyph()
    {
        return new TextBlock
        {
            Text = "\U0001F3AE",
            FontSize = 36,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    private static Image CreateSystemIconImage(Bitmap bitmap, double displayWidth, double displayHeight)
    {
        return new Image
        {
            Source = bitmap,
            Height = displayHeight,
            Width = displayWidth,
            Stretch = Stretch.Uniform
        };
    }

    internal static string GetSystemIconCacheKey(string path, int decodeWidth)
    {
        long lastWriteTicks = 0;
        try
        {
            lastWriteTicks = File.GetLastWriteTimeUtc(path).Ticks;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The file disappeared between the existence check and here; the caller's
            // decode attempt will fall back to the glyph.
        }

        return $"{path}|{decodeWidth}|{lastWriteTicks}";
    }

    /// <summary>
    ///     Decodes queued system icons on the thread pool in small batches and applies
    ///     them to their original slots as they finish, so the grid stays responsive and
    ///     the first paint never waits for disk image decoding.
    /// </summary>
    private async Task LoadSystemIconsAsync(List<SystemIconRequest> requests)
    {
        const int batchSize = 8;

        // Give the first frame (and its layout of the 85 cards) a head start before
        // decoding the icon PNGs on the thread pool. The fallback glyphs are already
        // visible; decoding immediately only competed with the first paint.
        await Task.Delay(TimeSpan.FromMilliseconds(150));

        for (var offset = 0; offset < requests.Count; offset += batchSize)
        {
            var batch = requests.GetRange(offset, Math.Min(batchSize, requests.Count - offset));

            var decoded = await Task.Run(() =>
            {
                var results = new List<(SystemIconRequest Request, Bitmap? Bitmap)>(batch.Count);
                foreach (var request in batch)
                {
                    try
                    {
                        using var stream = File.OpenRead(request.Path);
                        var bitmap = Bitmap.DecodeToWidth(stream, request.DecodeWidth,
                            BitmapInterpolationMode.LowQuality);
                        SystemIconCache[GetSystemIconCacheKey(request.Path, request.DecodeWidth)] = bitmap;
                        results.Add((request, bitmap));
                    }
                    catch (Exception ex)
                    {
                        _logger.Debug(ex, "Failed to decode the system icon '{IconPath}'", request.Path);
                        results.Add((request, null));
                    }
                }

                return results;
            });

            foreach (var (request, bitmap) in decoded)
            {
                // The grid may have been rebuilt (Edit/Delete) while the decode ran;
                // only apply the icon when its slot is still in the visual tree.
                if (bitmap is null || request.Holder.Parent is null) continue;
                request.Holder.Child = CreateSystemIconImage(bitmap, request.DisplayWidth,
                    request.DisplayHeight);
            }
        }
    }
}
