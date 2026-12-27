// SCM-start
using System.Globalization;
using System.Linq;
using System.Numerics;
using Content.Client._SCM.UserInterface.Hud;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Controls;
using Content.Shared.CCVar;
using Robust.Client;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;
using Robust.Shared.Utility;
// SCM-end

namespace Content.Client.Shuttles.UI;

/// <summary>
/// The map marker sends the same requests as the radar marker on NAV, both can fly the autopilot there or remove it.
/// </summary>
public sealed partial class ShuttleConsoleWindow
{
    public event Action? OnClearTarget;
    public event Action? OnAutopilotStop;

    private void InitializeMapTarget()
    {
        MapContainer.OnSetTargetCoordinates += (entity, position) => OnSetTargetCoordinates?.Invoke(entity, position);
        MapContainer.OnSetHideTarget += (entity, hide) => OnSetHideTarget?.Invoke(entity, hide);
        MapContainer.OnClearTarget += () => OnClearTarget?.Invoke();
        MapContainer.OnAutopilotStop += () => OnAutopilotStop?.Invoke(); // SCM

        NavContainer.OnTargetAutopilot += (coords, angle) => RequestAutopilot?.Invoke(coords, angle);
        NavContainer.OnClearTarget += () => OnClearTarget?.Invoke();
        NavContainer.OnAutopilotStop += () => OnAutopilotStop?.Invoke();
        NavContainer.OnAutopilotObject += () => MapContainer.AutopilotToSelected();

        // -- выбранный объект общий для NAV и карты
        NavContainer.HasMapSelection = () => MapContainer.HasSelection;
        NavContainer.OnSelectionChanged += entity => MapContainer.SelectEntity(entity);
        MapContainer.OnSelectionChanged += entity => NavContainer.SelectEntity(entity);
        MapContainer.DockSource = NavContainer.GetDocks;
        // SCM-start
        var entries = ReadBookmarks();
        AddBookmarkControls(NavContainer.BookmarkHost, "Nav", () => NavContainer.BookmarkPosition, NavContainer.LoadBookmark, entries);
        AddBookmarkControls(MapContainer.BookmarkHost, "Map", () => MapContainer.BookmarkPosition, MapContainer.LoadBookmark, entries, MapContainer);
        // SCM-end
    }

    // SCM-start
    private const int BookmarkLimit = 64;
    private const int BookmarkNameLimit = 32;
    internal sealed record Bookmark(string Name, Vector2 Position);

    [Dependency] private IConfigurationManager _bookmarkConfig = default!;
    [Dependency] private IClientNetManager _bookmarkNet = default!;
    [Dependency] private IGameController _bookmarkGame = default!;

    private event Action<List<Bookmark>, OptionButton, Bookmark?>? BookmarksChanged;

    private ResPath BookmarkPath(bool legacy = false)
    {
        var server = _bookmarkConfig.GetCVar(CCVars.ServerId);
        var address = _bookmarkGame.LaunchState.Ss14Address?.Split('?', 2)[0]
                      ?? _bookmarkNet.ServerChannel?.RemoteEndPoint.ToString() ?? "local";
        var user = _cameraPlayers.LocalSession?.UserId.ToString() ?? "local";
        return BookmarkFile(server, address, user, legacy);
    }

    private static ResPath BookmarkFile(string server, string address, string user, bool legacy)
    {
        // Stable FNV-1a over the full UTF-16 values. File names must also work on case-insensitive volumes.
        static ulong Key(string value)
        {
            var hash = 14695981039346656037UL;
            foreach (var c in value)
                hash = unchecked((hash ^ c) * 1099511628211UL);

            return hash;
        }

        if (!legacy)
            return new ResPath($"/shuttle_bookmarks/v2/{Key(server):x16}_{Key(address):x16}_{user}.txt");

        static string Part(string value) =>
            new(value.Take(64).Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());

        return new ResPath($"/shuttle_bookmarks/{Part(server)}_{Part(address)}_{user}.txt");
    }

    private static bool ValidBookmarkName(string name) =>
        name.Length is > 0 and <= BookmarkNameLimit && !name.Any(char.IsControl);

    private List<Bookmark>? ReadBookmarks()
    {
        try
        {
            var data = _consoleResources.UserData;
            var entries = new List<Bookmark>();

            ResPath? ExistingFile(ResPath file)
            {
                if (data.Exists(file))
                    return file;

                // A previous save may have stopped between the two renames.
                var backup = new ResPath($"{file}.bak");
                return data.Exists(backup) ? backup : null;
            }

            // Import old bookmarks on first use, but never overwrite the shared legacy file.
            var path = ExistingFile(BookmarkPath()) ?? ExistingFile(BookmarkPath(legacy: true));
            if (path == null)
                return entries;

            using var reader = data.OpenText(path.Value);
            if (reader.BaseStream.Length > 16384)
                return null;

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (reader.ReadLine() is { } line && entries.Count < BookmarkLimit)
            {
                var fields = line.Split('\t');
                if (fields.Length != 3 ||
                    !float.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
                    !float.TryParse(fields[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ||
                    !float.IsFinite(x) || !float.IsFinite(y))
                    continue;

                var name = fields[0].Trim();
                if (ValidBookmarkName(name) && names.Add(name))
                    entries.Add(new Bookmark(name, new Vector2(x, y)));
            }

            return entries;
        }
        catch (Exception e)
        {
            Logger.GetSawmill("shuttle").Warning($"Failed to load bookmarks: {e.Message}");
            return null;
        }
    }

    private bool WriteBookmarks(List<Bookmark> entries)
    {
        try
        {
            var path = BookmarkPath();
            var data = _consoleResources.UserData;
            data.CreateDir(path.Directory);
            // SCM-start: UserData.Rename cannot overwrite an existing file.
            var pending = new ResPath($"{path}.tmp");
            var backup = new ResPath($"{path}.bak");
            if (data.IsDir(path) || data.IsDir(backup))
                return false;

            using (var writer = data.OpenWriteText(pending))
            {
                foreach (var (name, point) in entries)
                {
                    var x = point.X.ToString("R", CultureInfo.InvariantCulture);
                    var y = point.Y.ToString("R", CultureInfo.InvariantCulture);
                    writer.WriteLine($"{name}\t{x}\t{y}");
                }
            }

            if (data.Exists(path))
            {
                if (data.Exists(backup))
                    data.Delete(backup);
                data.Rename(path, backup);
            }

            try
            {
                data.Rename(pending, path);
            }
            catch
            {
                if (!data.Exists(path) && data.Exists(backup))
                    data.Rename(backup, path);
                throw;
            }
            // SCM-end
            return true;
        }
        catch (Exception e)
        {
            Logger.GetSawmill("shuttle").Warning($"Failed to save bookmarks: {e.Message}");
            return false;
        }
    }

    private void AddBookmarkControls(BoxContainer host, string prefix, Func<Vector2?> position,
        Action<Vector2> load, List<Bookmark>? initial, MapScreen? map = null)
    {
        var name = new LineEdit
        {
            Name = prefix + "BookmarkName",
            PlaceHolder = Loc.GetString("shuttle-console-bookmark-name"),
            HorizontalExpand = true,
            IsValid = text => text.Length <= BookmarkNameLimit && !text.Any(char.IsControl),
            StyleClasses = { ConsoleStyles.Input },
        };
        var save = new Button
        {
            Name = prefix + "BookmarkSave",
            Text = Loc.GetString("shuttle-console-bookmark-save").ToUpperInvariant(),
            SetWidth = 100,
            StyleClasses = { ConsoleStyles.Stick, ConsoleStyles.Green },
        };
        var list = new OptionButton
        {
            Name = prefix + "BookmarkList",
            ToolTip = Loc.GetString("shuttle-console-bookmark-hint"),
            HorizontalExpand = true,
            PrefixMargin = false,
            StyleClasses = { LobbyHudStyles.Option },
            OptionStyleClasses = { ConsoleStyles.Thin },
        };
        list.OptionsScroll.MaxHeight = 220;
        foreach (var child in list.GetChild(0).Children)
        {
            if (child is Label label)
                label.ClipText = true;
        }
        var delete = new ConfirmButton
        {
            Name = prefix + "BookmarkDelete",
            Text = Loc.GetString("shuttle-console-bookmark-delete").ToUpperInvariant(),
            ConfirmationText = Loc.GetString("shuttle-console-bookmark-confirm").ToUpperInvariant(),
            SetWidth = 100,
            StyleClasses = { ConsoleStyles.Stick, ConsoleStyles.Red },
        };
        var error = new Label
        {
            Name = prefix + "BookmarkError",
            StyleClasses = { ConsoleStyles.Caption },
            FontColorOverride = HudPalette.Caution,
            ClipText = true,
            Visible = false,
        };
        host.AddChild(new BoxContainer { SeparationOverride = 3, MinHeight = 28, Children = { name, save } });
        host.AddChild(new BoxContainer { SeparationOverride = 3, MinHeight = 28, Children = { list, delete } });
        host.AddChild(error);

        void ShowError(string key)
        {
            error.Text = error.ToolTip = Loc.GetString(key);
            error.Visible = true;
        }

        void Refresh(List<Bookmark> entries, OptionButton source, Bookmark? added)
        {
            var selected = source == list ? added : list.SelectedMetadata as Bookmark;
            if (source != list || added != null)
                delete.ClearIsConfirming();

            list.Clear();
            list.AddItem(Loc.GetString("shuttle-console-bookmark-choose"));
            list.SetItemDisabled(0, true);
            foreach (var entry in entries)
            {
                var index = list.ItemCount;
                list.AddItem($"{entry.Name} · {entry.Position.X:F1} / {entry.Position.Y:F1}");
                list.SetItemMetadata(index, entry);
                if (entry == selected)
                    list.Select(index);
            }
            list.Disabled = entries.Count == 0;
            delete.Disabled = list.SelectedId == 0;
            map?.SetBookmarks(entries, list.SelectedId - 1);
            error.Visible = false;
        }

        void Change(bool adding)
        {
            // Another open console may have changed the same personal list.
            var entries = ReadBookmarks();
            if (entries == null)
            {
                ShowError("shuttle-console-bookmark-error");
                return;
            }

            Bookmark? added = null;
            if (adding)
            {
                var title = name.Text.Trim();
                if (!ValidBookmarkName(title) || position() is not { } point ||
                    !float.IsFinite(point.X) || !float.IsFinite(point.Y))
                {
                    ShowError("shuttle-console-bookmark-invalid");
                    return;
                }
                if (entries.Any(item => string.Equals(item.Name, title, StringComparison.OrdinalIgnoreCase)))
                {
                    ShowError("shuttle-console-bookmark-duplicate");
                    return;
                }
                if (entries.Count >= BookmarkLimit)
                {
                    ShowError("shuttle-console-bookmark-full");
                    return;
                }

                added = new Bookmark(title, point);
                entries.Add(added);
            }
            else if (list.SelectedMetadata is not Bookmark selected || !entries.Remove(selected))
            {
                BookmarksChanged?.Invoke(entries, list, null);
                return;
            }

            if (!WriteBookmarks(entries))
            {
                ShowError("shuttle-console-bookmark-error");
                return;
            }

            if (adding)
            {
                name.Text = string.Empty;
                name.ReleaseKeyboardFocus();
            }
            BookmarksChanged?.Invoke(entries, list, added);
        }

        save.OnPressed += _ => Change(true);
        name.OnTextEntered += _ => Change(true);
        name.OnTextChanged += _ => error.Visible = false;
        delete.OnPressed += _ => Change(false);
        list.OnItemSelected += args => SelectBookmark(args.Id);
        if (map != null)
            map.BookmarkClicked += index => SelectBookmark(index + 1);

        void SelectBookmark(int id)
        {
            if (!list.TrySelectId(id) || list.SelectedMetadata is not Bookmark selected)
                return;

            delete.ClearIsConfirming();
            delete.Disabled = false;
            error.Visible = false;
            load(selected.Position);
            map?.SelectBookmark(id - 1);
        }

        BookmarksChanged += Refresh;
        Refresh(initial ?? [], list, null);
        if (initial == null)
            ShowError("shuttle-console-bookmark-error");
    }
    // SCM-end
}
