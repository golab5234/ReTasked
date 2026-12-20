using System.Globalization;
using System.Windows;
using ReTasked.Core.Format;
using ReTasked.Core.Rec;
using ReTasked.Localization;

namespace ReTasked.Diagnostics;

/// <summary>Import of a TinyTask .rec file: TinyTask stores logical pixels of the recording screen, so the dialog asks for the
/// resolution and scaling of that screen (defaults: the current primary monitor, the scale suggested from the coordinate range).</summary>
public partial class RecImportWindow : Window
{
    private readonly byte[] _data;

    public RecImportWindow(string fileName, byte[] data, int physicalWidth, int physicalHeight, int currentScale)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        InitializeComponent();
        FileText.Text = fileName;
        WidthBox.Text = physicalWidth.ToString(CultureInfo.CurrentCulture);
        HeightBox.Text = physicalHeight.ToString(CultureInfo.CurrentCulture);
        foreach (var s in RecImporter.ScaleSteps)
        {
            ScaleBox.Items.Add(s.ToString(CultureInfo.CurrentCulture) + " %");
        }

        var suggested = RecImporter.SuggestScale(data, physicalWidth, physicalHeight, currentScale);
        ScaleBox.SelectedIndex = RecImporter.ScaleSteps.ToList().IndexOf(suggested);
        SuggestText.Text = string.Format(CultureInfo.CurrentCulture, Loc.Get("RecImport.Suggested"), suggested);
    }

    public RecImportResult? Result { get; private set; }

    private void OnImport(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(WidthBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var w) || w is < 320 or > 32_768
            || !int.TryParse(HeightBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var h) || h is < 200 or > 32_768
            || ScaleBox.SelectedIndex < 0)
        {
            ShowError(Loc.Get("State.BadNumber"));
            return;
        }

        var scale = RecImporter.ScaleSteps[ScaleBox.SelectedIndex];
        try
        {
            Result = RecImporter.Import(_data, new RecImportOptions(RecImporter.LogicalSize(w, scale), RecImporter.LogicalSize(h, scale), scale, PhysicalWidth: w, PhysicalHeight: h));
            DialogResult = true;
        }
        catch (MacroFormatException ex)
        {
            ShowError(ex.Message);
        }
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }
}
