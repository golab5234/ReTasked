using ReTasked.Core.Format;
using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;
using ReTasked.Core.Rec;
using ReTasked.Core.Recording;
using ReTasked.Core.Tests.Playback;
using Xunit;
using static ReTasked.Core.Tests.Format.FormatTestData;

namespace ReTasked.Core.Tests.Mapping;

public sealed class WindowPositionTests
{
    private static readonly MonitorInfo Main = new("A", new PixelRect(0, 0, 2560, 1440), 96, true);
    private static readonly MonitorInfo LeftOf = new("B", new PixelRect(-1920, 200, 1920, 1080), 144, false);
    private static readonly MonitorInfo Above = new("C", new PixelRect(0, -1080, 1920, 1080), 240, false);
    private static readonly MonitorLayout Three = new([Main, LeftOf, Above]);

    /// <summary>A desktop of windows that tests move, resize, cover and close.</summary>
    private sealed class Desktop : IWindowSource
    {
        public Dictionary<nint, (WindowIdentity Id, WindowView View)> Windows { get; } = [];

        public HashSet<nint> Covered { get; } = [];

        public nint Open(string title, string process = "game.exe", string cls = "Game", int x = 100, int y = 100, int w = 800, int h = 600)
        {
            nint handle = Windows.Count + 1;
            Windows[handle] = (new WindowIdentity(handle, title, cls, process), new WindowView(new PixelPoint(x, y), w, h, false));
            return handle;
        }

        public void Change(nint h, Func<WindowView, WindowView> change) => Windows[h] = (Windows[h].Id, change(Windows[h].View));

        public IReadOnlyList<WindowIdentity> Visible() => [.. Windows.Values.Select(w => w.Id)];

        public WindowIdentity? Identify(nint handle) => Windows.TryGetValue(handle, out var w) ? w.Id : null;

        public WindowView? View(nint handle) => Windows.TryGetValue(handle, out var w) ? w.View : null;

        public bool Reaches(nint handle, PixelPoint point) => !Covered.Contains(handle);

        /// <summary>The active window; 0 = the one that is asked for.</summary>
        public nint Active { get; set; }

        public bool ReachesCursor(nint handle) => !Covered.Contains(handle);

        public bool InFront(nint handle) => Active == 0 || Active == handle;
    }

    private static readonly WindowRef Game = new("My game", "Game", "game.exe", 800, 600, 96);

    private static MouseMoveAction Move(long ms, int x, int y, WindowRef? w = null) => new(ms * 1000, MouseTarget.ForWindow(new WindowPoint(w ?? Game, x, y)));

    private static MouseButtonAction Button(long ms, bool down, int x, int y, WindowRef? w = null) =>
        new(ms * 1000, MouseButton.Left, down, MouseTarget.ForWindow(new WindowPoint(w ?? Game, x, y)));

    private static MacroAction[] Click(int x, int y) => [Button(0, true, x, y), Button(20, false, x, y)];

    private static (PlaybackResult? Result, Rig Rig, string? Problem) Play(Desktop desktop, IReadOnlyList<MacroAction> actions, MonitorLayout? layout = null, nint chosen = 0, Action<int>? onWait = null)
    {
        var rig = new Rig();
        rig.Waiter.OnWait = onWait;
        var (mapper, problem, _) = WindowMapper.Find(WindowMapper.WindowsOf(actions), chosen, desktop);
        if (mapper is null)
        {
            return (null, rig, problem);
        }

        var translator = new ActionTranslator(a =>
        {
            var p = mapper.Map(a, layout ?? Three);
            return (p.X, p.Y);
        }, false);
        rig.Engine.BeforeInput = mapper.CheckInput;
        var result = rig.Engine.Run(actions, translator, new PlaybackOptions());
        return (result, rig, result.MessageKey);
    }

    private static List<(int X, int Y)> Moves(Rig rig) => [.. rig.Sink.Events.Where(e => e.Kind == InputKind.MoveAbsolute).Select(e => (e.X, e.Y))];

    private static void AssertNothingClicked(Rig rig) => Assert.DoesNotContain(rig.Sink.Events, e => e.Kind == InputKind.Button && e.Down);

    // ---- file format

    [Fact]
    public void M2_055_Window_positions_round_trip_as_critical_types_with_the_window_in_the_header()
    {
        var polish = new WindowRef("Za\u017C\u00F3\u0142\u0107 - Notatnik", "Notepad", "Notepad.exe", 640, 480, 144);
        var m = SampleMacro();
        m.Actions.AddRange([Move(50, -5, 10), Button(51, true, 1, 2), Button(52, false, 1, 2), Move(53, 7, 8, polish)]);
        var file = Write(m);
        var json = ReadEntryText(file, MacroFormat.MacroEntry);
        Assert.Equal(4, json.Split("\"critical\":true").Length - 1);
        Assert.Contains("\"windowMove\"", json, StringComparison.Ordinal);
        Assert.Contains("\"windowButton\"", json, StringComparison.Ordinal);
        var back = Read(file);
        Assert.Equal(((MouseMoveAction)m.Actions[^1]).Target, ((MouseMoveAction)back.Actions[^1]).Target);
        Assert.Equal(((MouseButtonAction)m.Actions[^2]).Target, ((MouseButtonAction)back.Actions[^2]).Target);
        Assert.Equal(file, Write(back));
    }

    [Fact]
    public void M2_055_A_macro_without_window_positions_has_no_window_list() =>
        Assert.DoesNotContain("windows", ReadEntryText(Write(SampleMacro()), MacroFormat.MacroEntry), StringComparison.Ordinal);

    [Fact]
    public void M2_055_An_older_version_refuses_to_play_and_keeps_the_positions()
    {
        // A version without window positions knows neither the types nor the header list.
        var m = new Macro { Actions = { Move(0, 5, 6) } };
        var json = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(ReadEntryText(Write(m), MacroFormat.MacroEntry))!;
        var action = (System.Text.Json.Nodes.JsonObject)json["actions"]![0]!.DeepClone();
        action["type"] = "unknownToTheOldVersion";
        var unknown = Assert.IsType<UnknownAction>(ActionCodec.FromJson(action, [Primary]));
        Assert.True(unknown.Critical);
        Assert.Equal(PlaybackOutcome.Failed, new Rig().Run([unknown]).Outcome);
    }

    [Theory]
    [InlineData("\"win\":0", "\"win\":1")]
    [InlineData("\"win\":0", "\"win\":-1")]
    [InlineData("\"ox\":5", "\"ox\":100001")]
    [InlineData("\"oy\":6", "\"oy\":-2147483648")]
    [InlineData("\"oy\":6", "\"oy\":1.5")]
    [InlineData("\"w\":800", "\"w\":0")]
    [InlineData("\"h\":600", "\"h\":70000")]
    [InlineData("\"dpi\":96", "\"dpi\":1")]
    [InlineData("\"class\":\"Game\"", "\"class\":\"\"")]
    [InlineData("\"title\":\"My game\"", "\"title\":\"\\ud800\"")]
    [InlineData("\"title\":\"My game\"", "\"title\":null")]
    public void M2_055_Broken_window_values_are_a_format_error(string good, string bad)
    {
        var m = new Macro { Actions = { Move(0, 5, 6) } };
        var json = ReadEntryText(Write(m), MacroFormat.MacroEntry);
        Assert.Contains(good, json, StringComparison.Ordinal);
        Assert.Throws<MacroFormatException>(() => Read(Zip((MacroFormat.MacroEntry, Utf8(json.Replace(good, bad, StringComparison.Ordinal))))));
    }

    [Fact]
    public void M2_055_An_export_to_rec_leaves_window_positions_out_and_counts_them()
    {
        var m = new Macro();
        m.Actions.AddRange(Click(1, 2));
        Assert.Equal(2, RecExporter.LostActions(m));
        Assert.Empty(RecExporter.Export(m)); // an offset must never become a screen position
    }

    [Fact]
    public void M2_055_A_window_position_can_never_be_mapped_to_the_screen() =>
        Assert.Throws<ArgumentException>(() => CoordinateMapper.Map(MouseTarget.ForWindow(new WindowPoint(Game, 5, 6)), Three));

    // ---- playback

    [Theory]
    [InlineData(100, 100)]
    [InlineData(-1900, 250)] // the monitor on the left
    [InlineData(50, -1000)] // the monitor above
    public void M2_057_Clicks_follow_the_window_to_any_monitor(int x, int y)
    {
        var d = new Desktop();
        d.Open("My game", x: x, y: y);
        var (result, rig, _) = Play(d, Click(10, 20)); // same size in pixels: another scale does not matter
        Assert.Equal(PlaybackOutcome.Completed, result!.Outcome);
        Assert.All(Moves(rig), p => Assert.Equal((x + 10, y + 20), p));
    }

    [Fact]
    public void M2_057_A_window_moved_during_playback_is_followed()
    {
        var d = new Desktop();
        var h = d.Open("My game");
        var actions = new List<MacroAction>();
        for (var i = 0; i < 10; i++)
        {
            actions.AddRange([Button(i * 100, true, 1, 1), Button((i * 100) + 20, false, 1, 1)]);
        }

        var (_, rig, _) = Play(d, actions, onWait: n => d.Change(h, v => v with { Origin = new PixelPoint(100 + n, 100) }));
        Assert.True(Moves(rig).Distinct().Count() >= 10);
    }

    [Fact]
    public void M2_057_Dragging_the_title_bar_does_not_chase_the_window()
    {
        var d = new Desktop();
        var h = d.Open("My game");
        MacroAction[] drag = [Button(0, true, 50, -10), Move(10, 60, -10), Move(20, 80, -10), Button(30, false, 80, -10), Move(40, 0, 0)];
        // The window follows the cursor, as Windows does it.
        var (_, rig, _) = Play(d, drag, onWait: n => d.Change(h, v => v with { Origin = new PixelPoint(100 + (n * 10), 100) }));
        Assert.Equal([(150, 90), (160, 90), (180, 90), (180, 90)], Moves(rig).Take(4).Select(p => (p.X - Moves(rig)[0].X + 150, p.Y)));
        Assert.NotEqual((100, 100), Moves(rig)[4]); // after the release the new corner counts
    }

    [Fact]
    public void M2_057_Missing_ambiguous_and_wrong_windows_are_refused_before_anything_is_sent()
    {
        var d = new Desktop();
        var other = d.Open("Mail", "mail.exe", "Mail");
        var fake = d.Open("My game", "evil.exe");
        Assert.Equal(WindowMapper.MissingKey, Play(d, Click(1, 1)).Problem);
        Assert.Equal(WindowMapper.OtherKey, Play(d, Click(1, 1), chosen: other).Problem);
        Assert.Equal(WindowMapper.OtherKey, Play(d, Click(1, 1), chosen: fake).Problem); // same title, another program
        Assert.Equal(WindowMapper.OtherKey, Play(d, Click(1, 1), chosen: 99).Problem); // chosen earlier, closed since
        var level2 = d.Open("My game - level 2");
        Assert.Equal(WindowMapper.MissingKey, Play(d, Click(1, 1)).Problem); // another title is never guessed...
        Assert.Equal(PlaybackOutcome.Completed, Play(d, Click(1, 1), chosen: level2).Result!.Outcome); // ...but may be chosen
        d.Open("My game");
        d.Open("My game");
        Assert.Equal(WindowMapper.AmbiguousKey, Play(d, Click(1, 1)).Problem);
    }

    [Fact]
    public void M2_057_A_window_closed_or_minimised_in_the_middle_ends_playback_with_everything_released()
    {
        foreach (var (key, end) in new (string, Action<Desktop, nint>)[]
        {
            (WindowMapper.ClosedKey, (d, h) => d.Windows.Remove(h)),
            (WindowMapper.MinimisedKey, (d, h) => d.Change(h, v => v with { Minimised = true, Origin = new PixelPoint(-32000, -32000) })),
        })
        {
            var d = new Desktop();
            var h = d.Open("My game");
            MacroAction[] actions = [new KeyAction(0, 0xA0, 0x2A, false, true), Button(10, true, 5, 5), Move(20, 6, 6), Move(500, 7, 7), Button(510, false, 7, 7), .. new[] { Button(600, true, 9, 9) }];
            var (result, rig, _) = Play(d, actions, onWait: n =>
            {
                if (n == 3)
                {
                    end(d, h);
                }
            });
            Assert.Equal(key, result!.MessageKey);
            Assert.Contains("My game", result.Reason, StringComparison.Ordinal);
            Assert.True(rig.Sink.NothingHeld);
            Assert.Single(rig.Sink.Events, e => e.Kind == InputKind.Button && e.Down);
        }
    }

    [Theory]
    [InlineData(700, 550, 800, 600, 100, 100, null)] // unchanged
    [InlineData(700, 550, 1200, 900, 100, 100, null)] // larger: the same pixel
    [InlineData(300, 200, 400, 300, 100, 100, null)] // smaller, still inside
    [InlineData(700, 550, 400, 300, 100, 100, WindowMapper.TooSmallKey)]
    [InlineData(300, 200, 1200, 900, -1900, 250, WindowMapper.ScaledKey)] // Windows enlarged it on the 150 % monitor
    [InlineData(300, 200, 800, 600, 2300, 1300, WindowMapper.OffScreenKey)]
    [InlineData(-5, -20, 800, 600, 100, 100, null)] // the title bar
    public void M2_057_Resized_rescaled_and_off_screen_windows_never_get_a_wrong_click(int ox, int oy, int w, int h, int x, int y, string? expected)
    {
        var d = new Desktop();
        d.Open("My game", x: x, y: y, w: w, h: h);
        var (result, rig, _) = Play(d, Click(ox, oy));
        Assert.Equal(expected, result!.MessageKey);
        if (expected is null)
        {
            Assert.Equal((x + ox, y + oy), Moves(rig)[0]);
        }
        else
        {
            AssertNothingClicked(rig);
        }
    }

    [Fact]
    public void M2_057_A_covered_window_is_not_clicked()
    {
        var d = new Desktop();
        d.Covered.Add(d.Open("My game"));
        var (result, rig, _) = Play(d, Click(5, 5));
        Assert.Equal(WindowMapper.CoveredKey, result!.MessageKey);
        AssertNothingClicked(rig);
    }

    [Theory]
    [InlineData(795, -20)] // the close button in the title bar
    [InlineData(-300, 2000 - 1400)] // another program or the taskbar
    public void M2_057_A_click_outside_the_inside_of_the_window_is_checked_too(int x, int y)
    {
        var d = new Desktop();
        d.Covered.Add(d.Open("My game", x: 400));
        var (result, rig, _) = Play(d, Click(x, y));
        Assert.Equal(WindowMapper.OutsideKey, result!.MessageKey);
        AssertNothingClicked(rig);
    }

    [Fact]
    public void M2_057_Keys_and_text_stop_when_another_window_becomes_active()
    {
        foreach (var close in new[] { false, true })
        {
            var d = new Desktop();
            var h = d.Open("My game");
            var other = d.Open("Mail", "mail.exe", "Mail");
            MacroAction[] actions = [.. Click(5, 5), new KeyAction(100_000, 0xA0, 0x2A, false, true), new TypeTextAction(200_000, new string('a', 400)), new KeyAction(300_000, 0xA0, 0x2A, false, false)];
            var (result, rig, _) = Play(d, actions, onWait: n =>
            {
                if (n == 20)
                {
                    d.Active = other;
                    if (close)
                    {
                        d.Windows.Remove(h);
                    }
                }
            });
            Assert.Equal(close ? WindowMapper.ClosedKey : WindowMapper.NotInFrontKey, result!.MessageKey);
            Assert.InRange(rig.Sink.Events.Count(e => e.Kind == InputKind.Unicode && e.Down), 1, 100);
            Assert.True(rig.Sink.NothingHeld); // Shift was held
        }
    }

    [Fact]
    public void M2_057_A_key_release_is_never_refused()
    {
        var d = new Desktop();
        d.Open("My game");
        var other = d.Open("Start", "start.exe", "Start");
        MacroAction[] actions = [Move(0, 5, 5), new KeyAction(100_000, 0x5B, 0x5B, true, true), new KeyAction(150_000, 0x5B, 0x5B, true, false)];
        var (result, _, _) = Play(d, actions, onWait: n => d.Active = n >= 3 ? other : 0);
        Assert.Equal(PlaybackOutcome.Completed, result!.Outcome);
    }

    [Fact]
    public void M2_057_The_wheel_never_scrolls_another_window()
    {
        var d = new Desktop();
        var h = d.Open("My game");
        MacroAction[] actions = [Move(0, 5, 5), new WheelAction(100_000, 120, false), new WheelAction(500_000, 120, false)];
        Assert.Equal(PlaybackOutcome.Completed, Play(d, actions).Result!.Outcome);
        d.Covered.Add(h);
        var (result, rig, _) = Play(d, actions);
        Assert.Equal(WindowMapper.CoveredKey, result!.MessageKey);
        Assert.DoesNotContain(rig.Sink.Events, e => e.Kind == InputKind.Wheel);
    }

    [Fact]
    public void M2_057_A_monitor_unplugged_during_playback_stops_a_click_that_left_the_screen()
    {
        var d = new Desktop();
        d.Open("My game", x: -1900, y: 250);
        var layout = Three;
        var actions = new[] { Button(0, true, 1, 1), Button(10, false, 1, 1), Button(500, true, 1, 1) };
        var rig = new Rig();
        var mapper = WindowMapper.Find(WindowMapper.WindowsOf(actions), 0, d).Mapper!;
        rig.Waiter.OnWait = n => layout = n >= 2 ? new MonitorLayout([Main]) : Three;
        var result = rig.Engine.Run(actions, new ActionTranslator(a =>
        {
            var p = mapper.Map(a, layout);
            return (p.X, p.Y);
        }, false), new PlaybackOptions());
        Assert.Equal(WindowMapper.OffScreenKey, result.MessageKey);
        Assert.True(rig.Sink.NothingHeld);
    }

    [Fact]
    public void M2_055_A_very_long_macro_with_window_positions_and_texts_round_trips()
    {
        var m = new Macro();
        for (var i = 0; i < 300_000; i++)
        {
            m.Actions.Add(Move(i, i % 800, i % 600, i % 2 == 0 ? Game : Game with { Width = 900 }));
        }

        m.Actions.AddRange(Enumerable.Range(0, 20).Select(i => new TypeTextAction(300_000_000 + i, new string('\u017C', TypeTextAction.MaxLength))));
        var file = Write(m);
        var back = Read(file);
        Assert.Equal(m.Actions.Count, back.Actions.Count);
        Assert.Equal(2, back.Actions.Take(300_000).Select(a => WindowMapper.TargetOf(a)!.InWindow!.Window).Distinct().Count());
        Assert.Equal(TypeTextAction.MaxLength, ((TypeTextAction)back.Actions[^1]).Text.Length);
    }

    [Fact]
    public void M2_055_A_title_with_a_broken_character_can_be_saved_and_opened()
    {
        var m = new Macro { Actions = { Move(0, 1, 2, Game with { Title = "a\uD800b" }) } };
        Assert.Equal((1, 2), (WindowMapper.TargetOf(Read(Write(m)).Actions[0])!.X, WindowMapper.TargetOf(m.Actions[0])!.Y));
    }

    [Fact]
    public void M2_057_Old_window_coordinates_without_a_window_are_recognised()
    {
        var old = CoordinateMapper.InClient(500, 400, Main, new PixelRect(100, 100, 800, 600));
        Assert.True(WindowMapper.HasUnknownWindow([new MouseMoveAction(0, old)]));
        Assert.False(WindowMapper.HasUnknownWindow([Move(0, 1, 1), new MouseMoveAction(0, MouseTarget.FromScreen(1, 1, Main)), new KeyAction(0, 1, 1, false, true)]));
    }

    [Fact]
    public void M2_057_A_very_long_title_does_not_fill_the_message()
    {
        var w = Game with { Title = new string('x', 1024) };
        var (_, _, window) = WindowMapper.Find([w], 0, new Desktop());
        Assert.InRange(window!.Length, 60, 90);
        Assert.Contains("game.exe", window, StringComparison.Ordinal);
    }

    // ---- recording

    private static Recorder Record(Desktop d, nint h, MonitorLayout layout) =>
        new(10_000_000, 0, layout, MouseRecordMode.Desktop) { Window = WindowRecorder.Start(d, h, layout) };

    /// <summary>As in the program: the window is looked at when the event arrives.</summary>
    private static void Hook(Recorder r, HookRecord e)
    {
        r.Window!.Observe(e.Qpc, r.Layout);
        r.AddHook(e);
    }

    private static HookRecord Mouse(long ms, int message, int x, int y) => HookRecord.Mouse(ms * 10_000, message, x, y, 0);

    [Fact]
    public void M2_056_Recorded_positions_are_offsets_of_the_window_wherever_it_moves()
    {
        var d = new Desktop();
        var h = d.Open("My game", x: -1900, y: 250);
        var r = Record(d, h, Three);
        Hook(r, Mouse(0, HookRecord.WmMouseMove, -1890, 270));
        d.Change(h, v => v with { Origin = new PixelPoint(50, -1000), Width = 640 });
        Hook(r, Mouse(1, HookRecord.WmLButtonDown, 60, -980));
        Hook(r, Mouse(2, HookRecord.WmLButtonUp, 60, -980));
        var points = r.Snapshot().Select(a => WindowMapper.TargetOf(a)!.InWindow!).ToList();
        Assert.All(points, p => Assert.Equal((10, 20), (p.X, p.Y)));
        Assert.Equal((800, 144), (points[0].Window.Width, points[0].Window.Dpi));
        Assert.Equal((640, 240), (points[1].Window.Width, points[1].Window.Dpi)); // the size it had then
        Assert.Single(WindowMapper.WindowsOf(r.Snapshot()));
    }

    [Fact]
    public void M2_056_A_recorded_title_bar_drag_replays_as_the_same_drag()
    {
        var d = new Desktop();
        var h = d.Open("My game");
        var r = Record(d, h, Three);
        Hook(r, Mouse(0, HookRecord.WmLButtonDown, 150, 90));
        d.Change(h, v => v with { Origin = new PixelPoint(110, 100) });
        Hook(r, Mouse(10, HookRecord.WmMouseMove, 160, 90));
        Hook(r, Mouse(20, HookRecord.WmLButtonUp, 160, 90));
        Hook(r, Mouse(30, HookRecord.WmMouseMove, 160, 90));
        Assert.Equal([(50, -10), (60, -10), (60, -10), (50, -10)], r.Snapshot().Select(a => WindowMapper.TargetOf(a)!.InWindow!).Select(p => (p.X, p.Y)));
    }

    [Fact]
    public void M2_056_A_minimised_or_closed_window_keeps_its_last_corner_and_cannot_start_a_recording()
    {
        var d = new Desktop();
        var h = d.Open("My game");
        var r = Record(d, h, Three);
        d.Change(h, v => v with { Minimised = true, Origin = new PixelPoint(-32000, -32000), Width = 0, Height = 0 });
        Assert.Null(WindowRecorder.Start(d, h, Three));
        Hook(r, Mouse(0, HookRecord.WmMouseMove, 110, 120));
        d.Windows.Clear();
        Assert.Null(WindowRecorder.Start(d, h, Three));
        Hook(r, Mouse(1, HookRecord.WmMouseMove, 110, 120));
        Assert.All(r.Snapshot(), a => Assert.Equal((10, 20), (WindowMapper.TargetOf(a)!.X, WindowMapper.TargetOf(a)!.Y)));
    }

    [Fact]
    public void M2_056_The_click_on_the_program_itself_is_still_left_out()
    {
        var d = new Desktop();
        var r = Record(d, d.Open("My game"), Three);
        Hook(r, Mouse(0, HookRecord.WmLButtonDown, 2000, 900));
        Hook(r, Mouse(50, HookRecord.WmLButtonUp, 2000, 900));
        r.ExcludeClick(60 * 10_000, new PixelPoint(2001, 900));
        Assert.Empty(r.Snapshot());
    }

    [Fact]
    public void M2_056_Events_stored_late_use_the_place_the_window_had_when_they_happened()
    {
        // The password check holds events back; meanwhile the user drags the window by its title bar.
        var d = new Desktop();
        var h = d.Open("My game");
        var r = Record(d, h, Three);
        var held = new List<HookRecord>();
        foreach (var (e, x) in new[] { (Mouse(0, HookRecord.WmLButtonDown, 150, 90), 100), (Mouse(10, HookRecord.WmMouseMove, 350, 90), 300), (Mouse(20, HookRecord.WmLButtonUp, 350, 90), 300), (Mouse(30, HookRecord.WmMouseMove, 350, 90), 500) })
        {
            r.Window!.Observe(e.Qpc, Three);
            held.Add(e);
            d.Change(h, v => v with { Origin = new PixelPoint(x, 100) });
        }

        held.ForEach(e => r.AddHook(e));
        Assert.Equal([(50, -10), (250, -10), (250, -10), (50, -10)], r.Snapshot().Select(a => WindowMapper.TargetOf(a)!.InWindow!).Select(p => (p.X, p.Y)));
    }

    // ---- preview and editor

    [Fact]
    public void M2_058_The_preview_names_the_window_in_every_line_and_shows_hidden_characters()
    {
        var w = Game with { Title = "Bank\u202Etxt" };
        var lines = MacroPreview.Lines([Button(0, true, 5, 6, w), Move(1, -5, 6, w)]).ToList();
        Assert.Contains("at (5, 6) in window \"Bank<U+202E>txt\" (game.exe)", lines[0], StringComparison.Ordinal);
        Assert.Contains("outside its content", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void M2_058_The_editor_keeps_the_window_when_a_position_changes()
    {
        var edit = new MacroEditor(new Macro { Actions = { Click(1, 2)[0], Click(1, 2)[1] } });
        var row = Assert.Single(edit.Rows);
        Assert.True(row.Paired);
        var moved = MouseTarget.ForWindow(new WindowPoint(Game, 30, 40));
        Assert.True(edit.EditRow(0, new MouseButtonAction(0, MouseButton.Left, true, moved), 0, 20_000));
        Assert.All(edit.Build().Actions, a => Assert.Equal(new WindowPoint(Game, 30, 40), WindowMapper.TargetOf(a)!.InWindow));
    }
}
