using Avalonia.Controls;
using EnvStackUI.App.ViewModels;

namespace EnvStackUI.App.Views;

public sealed partial class BottomLogsDrawerView : UserControl
{
    public BottomLogsDrawerView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm)
            {
                vm.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(MainWindowViewModel.FilteredLogContent) && vm.LogAutoScroll)
                    {
                        DrawerLogScroll?.ScrollToEnd();
                    }
                };
            }
        };
    }
}
