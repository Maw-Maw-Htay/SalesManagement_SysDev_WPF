using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SalesManagement_SysDev;

public partial class InventoryNumberBox : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string),
        typeof(InventoryNumberBox), new FrameworkPropertyMetadata("0", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(nameof(Minimum), typeof(int),
        typeof(InventoryNumberBox), new PropertyMetadata(0));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public int Minimum { get => (int)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }

    public InventoryNumberBox()
    {
        InitializeComponent();
        DataObject.AddPastingHandler(NumberInput, Number_Pasting);
    }

    private void Increase_Click(object sender, RoutedEventArgs e) => Step(1);
    private void Decrease_Click(object sender, RoutedEventArgs e) => Step(-1);

    private void Step(int amount)
    {
        if (!TryParse(Text, out var value)) value = Math.Max(Minimum, 0);
        var next = Math.Clamp((long)value + amount, Minimum, int.MaxValue);
        SetCurrentValue(TextProperty, next.ToString(CultureInfo.InvariantCulture));
        NumberInput.Focus();
        NumberInput.CaretIndex = NumberInput.Text.Length;
    }

    private void Number_PreviewTextInput(object sender, TextCompositionEventArgs e) => e.Handled = !Accepts(e.Text);

    private void Number_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetData(DataFormats.UnicodeText) is not string value || !Accepts(value))
            e.CancelCommand();
    }

    private bool Accepts(string inserted)
    {
        var text = NumberInput.Text.Remove(NumberInput.SelectionStart, NumberInput.SelectionLength)
            .Insert(NumberInput.SelectionStart, inserted);
        return text.Length == 0 || Minimum < 0 && text is "+" or "-"
            || TryParse(text, out var value) && value >= Minimum;
    }

    internal static bool TryParse(string? text, out int value) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
}
