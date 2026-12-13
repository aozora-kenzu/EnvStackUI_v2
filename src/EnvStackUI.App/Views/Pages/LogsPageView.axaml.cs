using Avalonia.Controls;
using EnvStackUI.App.ViewModels;

namespace EnvStackUI.App.Views.Pages;

public sealed partial class LogsPageView : UserControl
{
    public LogsPageView()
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
                        FullLogScroll?.ScrollToEnd();
                    }
                };
            }
        };
    }
}
