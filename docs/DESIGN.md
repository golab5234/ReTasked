# DESIGN

How ReTasked looks and behaves on screen. All values live in one resource dictionary, `src/ReTasked/Themes/Tokens.xaml`; XAML never uses a literal colour, size or duration outside it. Icons live in `src/ReTasked/Themes/Icons.xaml`.

## Principles
- Looks like a native Windows 11 (Fluent 2) application, also on Windows 10: Segoe UI Variable (system font, not bundled; Segoe UI on Windows 10), rounded corners, the Windows accent colour.
- Dark by default, light and high contrast in settings; switching needs no restart.
- OLED-friendly: no large bright areas, no pure white text on pure black, nothing static and bright for hours, no endless animation.
- State is never shown by colour alone: every state also has a shape and a text label.
- All surfaces are solid: no Mica and no transparency.

## Colour tokens
Keys are `Color.*` (Color) with a matching `Brush.*` (SolidColorBrush) of the same name.

| Token | Dark (default) | Light | Use |
|---|---|---|---|
| Surface.Base | #141318 | #F7F6FA | window and bar background |
| Surface.Raised | #1E1D24 | #FFFFFF | cards, panels, Advanced panel |
| Surface.Overlay | #26252E | #EFEDF4 | menus, tooltips, flyouts |
| Stroke.Subtle | #33313D | #DAD7E2 | separators, control borders |
| Text.Primary | #EDEBF2 | #1B1A21 | main text and icons |
| Text.Secondary | #A9A6B5 | #5B5866 | hints, labels, idle state |
| Text.Disabled | #6E6B7A | #9A97A5 | disabled controls (no contrast requirement) |
| Accent | system accent | system accent | primary buttons, focus, selection; fallback Brand |
| Brand | #6C4CE0 | #6C4CE0 | icon and fallback accent only |
| State.Recording | #EC5D5E | #CE2C31 | recording: red dot (pulses, can be switched off) + "REC" |
| State.Playing | #30A46C | #18794E | playing: triangle + "Playing" |
| State.Paused | #F5C451 | #946800 | paused: two bars + "Paused" |
| State.Idle | = Text.Secondary | = Text.Secondary | idle: square outline + "Ready" |

- High contrast: every token maps to the matching `SystemColors` key (Window, WindowText, GrayText, Highlight, HighlightText); state colours are replaced by system colours and the shape + text carries the meaning.
- Contrast: Text.Primary, Text.Secondary and the four state colours are at least 4.5:1 on Surface.Base and Surface.Raised in both themes (WCAG AA), checked by a unit test that reads Tokens.xaml.

## Spacing and size tokens (DIP, 4-point grid)
| Token | Value |
|---|---|
| Space.XS / S / M / L / XL / XXL | 4 / 8 / 12 / 16 / 24 / 32 |
| Radius.Control | 4 |
| Radius.Overlay | 8 (windows, menus, bar) |
| Target.Min | 24 (WCAG 2.5.8; nothing clickable is smaller) |
| Bar.Button | 32 |
| Bar.Height | 40 |
| Bar.DimOpacity | 0.35 (content opacity of the idle bar) |
| Bar.Peek | 4 (visible strip of a bar hidden at an edge) |
| Field.Width | 72 (number fields) |
| Icon.S / M / L | 16 / 20 / 24 |
| Stroke.Width | 1 |

UI size S / M / L scales the whole tree with one LayoutTransform: 0.875 / 1.0 / 1.25, for the bar and every window.

## Type scale (Segoe UI Variable; size / line height in DIP)
| Token | Size / line | Weight | Use |
|---|---|---|---|
| Type.Caption | 12 / 16 | Regular | tooltips, hotkey hints, status |
| Type.Body | 14 / 20 | Regular | default text |
| Type.BodyStrong | 14 / 20 | SemiBold | labels, buttons |
| Type.Subtitle | 20 / 28 | SemiBold | section headers |
| Type.Title | 28 / 36 | SemiBold | window titles (editor, settings) |

## Motion tokens
| Token | Value |
|---|---|
| Motion.Fast | 100 ms (hover, press) |
| Motion.Normal | 200 ms (Advanced panel, bar slide-out; the maximum) |
| Motion.PulsePeriod | 1200 ms (recording dot; stops with the system setting or the user's choice) |

All animations are off when Windows "Animation effects" is off (`SPI_GETCLIENTAREAANIMATION`).

## Compact bar
- The bar keeps a Windows taskbar button when other windows close. Activating or restoring the bar wakes it from idle.
- Minimize and Close stay at the right edge in both label modes. Minimize preserves the foreground app. Close follows the same unsaved recording check as Exit.
- A small horizontal bar of icon buttons in three rounded capsules on a solid surface: file (Open, Save) | main actions (Record, Play/Stop, Loop, Speed) | options (Action preview, Options, Menu). Record and Play are the main actions: a resting fill, and while active a filled red (recording) or green (playing) button whose icon becomes the stop square, with the state text beside it (never colour alone). Optional labels under the icons ("Show labels under icons", on by default). They live inside the bar, so dimming, hiding and drift treat them like the icons.
- Never takes focus from a game; every bar command also has a global hotkey; a "bar keyboard mode" makes it reachable by keyboard and screen readers; "Move bar to..." is the alternative to dragging.
- Snaps to work-area edges whatever side the taskbar is on; remembers its position per monitor layout and comes back to a visible screen when a monitor is unplugged.
- Idle: the bar stays awake while a dialog or another visible ReTasked window is open. Notifications and minimized windows do not hold it awake. After idle time it can dim or hide at a screen edge, sliding out on mouse-over.
- Excluded from screen capture, so it never appears in screenshots.
- Defaults: dims after 5 s, hides at a free outer edge after 10 s (never over the taskbar or towards a neighbouring monitor), drifts by up to 2 px once a minute while dimmed. The idle states are click-through; a 15 Hz cursor poll wakes the bar.
- Global hotkeys of the bar commands: Ctrl+Shift+F1 Open, F2 Save, F3 Loop, F4 Speed, F5 Settings, F6 Editor, F7 Advanced, F9 bar keyboard mode, F10 move the bar to the next position. Ctrl+Shift with F-keys types no character on any layout (Ctrl+Alt letters are AltGr letters on Polish keyboards).
- The Advanced panel turns bar keyboard mode on while it is open, so its fields can be typed into; Esc closes it.

## Icons
Own vector icons (Icons.xaml, one 16 x 16 grid, one 1.3-unit round stroke drawn by IconView, solid shapes for record, play, stop and the menu dots; open folder, arrow into a tray = save, two repeat arrows = loop, clock = speed, list with a pencil = action preview, gear = options, three dots = menu), legible from 16x16 to 256x256. Segoe Fluent Icons are not used (they cannot be redistributed). App icon: a play triangle inside a circular loop arrow in Brand violet.

## Controls
Every control type of the app has an implicit style in Styles.xaml built from Tokens.xaml (Button, TextBox, ComboBox and its list, CheckBox, RadioButton, ToolTip, ScrollBar, ScrollViewer, ListBox, ContextMenu, MenuItem, Separator): dark fields (Surface.Base) with a thin Stroke.Control border (at least 3:1), 6 px radius, 32 px height, an accent ring on keyboard focus, dimmed text on a flat field when disabled, hover and pressed fills derived in ThemeService. Cards (the Advanced panel) are 8 px radius on Surface.Raised with 16 px padding; sections have a header, labels left and controls right on an 8 px grid. One Primary button (accent fill, text white or black by contrast) per card or dialog, every other button is secondary. The app's own message window (MessageWindow) replaces the system MessageBox. High contrast maps every token to SystemColors; hover and selection are shown by a frame and a bar, not by a fill. Not themed by design: the system file dialogs, and the title bar (dark through DWM in the dark theme). The rest of the colours are tested (M1_041_Derived_colours_are_readable).

## Macro editor

Three cards side by side: add a step, the steps, the details of the selected step; below them the state (nothing changed, changes not applied, a field to correct). The three columns stay visible in the smallest window (760 x 380) and with the large interface size; there the explanations and the words on Undo, Redo and Delete go away and stay as tooltips.

- One icon for each kind of step, the same in the list and on the button that adds it.
- The place of a click or a move is pointed at: the editor hides, every monitor gets a light cover with a cross pointer and a hint in the half without the pointer, and the cover takes the click. The pixels can still be typed.
- Pauses from 10 ms are thin lines between the steps; shorter ones only in the details.
- Neighbouring mouse moves are one step when less than 100 ms lies between them and the place is of the same kind. This is only a view: the actions stay as recorded.
- A field has a name, a unit, one sentence of help and, when wrong, a red frame with an icon and a sentence that says what to enter. The sentence also goes to the help text of the input for screen readers.

## Accessibility

Full keyboard support in the editor, library and settings, `AutomationProperties.Name` on every control without a visible label, live regions for messages and previews that change, and WCAG 2.2 AA contrast.
