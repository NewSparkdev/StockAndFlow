using System.Windows;
using StockAndFlow.ViewModels;

namespace StockAndFlow.Views.Dialogs
{
    /// <summary>
    /// Changes a recorded sale: quantities, prices, and the fees, shipping and discount that
    /// are often only known once a marketplace order has settled.
    /// </summary>
    public partial class EditSaleDialog : Window
    {
        private bool _closing;

        public EditSaleDialog(EditSaleViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;

            viewModel.CloseRequested += (_, saved) =>
            {
                if (_closing)
                    return;
                _closing = true;
                DialogResult = saved;
            };
            Closing += (_, _) => _closing = true;
        }
    }
}
