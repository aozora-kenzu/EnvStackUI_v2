using Avalonia.Controls;

namespace EnvStackUI.App.Views;

public sealed partial class ModalOverlaysView : UserControl
{
    public ModalOverlaysView() => InitializeComponent();

    public void FocusPaletteSearch()
    {
        PaletteSearchInput?.Focus();
        PaletteSearchInput?.SelectAll();
    }
}
