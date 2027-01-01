using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SalesManagement_SysDev;

public partial class F_OrderHide : Window
{
    private readonly VisibilityChangeViewModel viewModel;

    public F_OrderHide(IReadOnlyCollection<int> orderIds, IOrderHideDataSource? source = null)
        : this(orderIds, restore: false, source)
    {
    }

    internal F_OrderHide(IReadOnlyCollection<int> orderIds, bool restore, IOrderHideDataSource? source = null)
        : this(close => new OrderHideViewModel(orderIds, close, restore, source)) { }

    internal F_OrderHide(Func<Action, VisibilityChangeViewModel> createViewModel)
    {
        InitializeComponent();
        viewModel = createViewModel(() => DialogResult = viewModel!.HasChanges);
        DataContext = viewModel;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(VisibilityChangeViewModel.IsComplete) && viewModel.HasAttempted
                && viewModel.IsComplete && !viewModel.IsBusy && !viewModel.IsRestore)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    if (IsVisible && viewModel.CanClose) DialogResult = true;
                }));
            }
            FrameworkElement? feedback = e.PropertyName switch
            {
                nameof(VisibilityChangeViewModel.ReasonError) when viewModel.ReasonError.Length > 0 => ReasonValidation,
                nameof(VisibilityChangeViewModel.Feedback) when viewModel.Feedback.Length > 0 => ResultFeedback,
                _ => null
            };
            if (feedback != null && IsLoaded)
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => feedback.BringIntoView()));
        };
        _ = new OrderHideWindowPlacement(this);
        Closing += (_, e) => e.Cancel = !viewModel.CanClose;
        Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            ReasonInput.Focus();
            Keyboard.Focus(ReasonInput);
        }));
    }

    internal IReadOnlyCollection<int> SuccessfulIds => viewModel.SuccessfulIds;
    public IReadOnlyCollection<int> SuccessfulOrderIds => SuccessfulIds;
    public int FailureCount => viewModel.FailureCount;
    public string FailureDetails => viewModel.FailureDetails;
    public bool HasAttempted => viewModel.HasAttempted;

    private void HeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        var element = e.OriginalSource as DependencyObject;
        while (element != null)
        {
            if (element is ButtonBase) return;
            element = element is FrameworkContentElement content ? content.Parent : VisualTreeHelper.GetParent(element);
        }
        if (viewModel.CanClose && e.ClickCount == 1 && e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
}
