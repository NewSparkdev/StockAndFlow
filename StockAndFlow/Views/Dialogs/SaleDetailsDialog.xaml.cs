using System.Windows;
using StockAndFlow.ViewModels;

namespace StockAndFlow.Views.Dialogs
{
    public partial class SaleDetailsDialog : Window
    {
        public SaleDetailsDialog()
        {
            InitializeComponent();
        }

        public SaleDetailsDialog(SaleDetailsViewModel viewModel) : this()
        {
            DataContext = viewModel;

            // Subscribe to close request
            viewModel.CloseRequested += (sender, result) =>
            {
                DialogResult = result;
                Close();
            };

            // After an edit the same transaction object comes back with new figures. Its
            // totals are computed, so nothing announces them; re-attaching redraws them all.
            viewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(SaleDetailsViewModel.Transaction))
                    return;
                DataContext = null;
                DataContext = viewModel;
            };
        }
    }
}
