using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace Pagewright.WpfDemo
{
    public partial class MainWindow : Window
    {
        readonly ObservableCollection<LineItem> _items = new ObservableCollection<LineItem>
        {
            new LineItem { Description = "Design review", Quantity = 4, UnitPrice = 120 },
            new LineItem { Description = "Implementation of the export module", Quantity = 12, UnitPrice = 95.5m },
            new LineItem { Description = "Documentation", Quantity = 3, UnitPrice = 80 },
        };

        public MainWindow()
        {
            InitializeComponent();
            ItemsGrid.ItemsSource = _items;
        }

        async void CreateButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog { Filter = "PDF document (*.pdf)|*.pdf", FileName = $"Invoice {NumberBox.Text}.pdf" };
            if (dialog.ShowDialog(this) != true) return;

            // Take the values on the UI thread, then build the PDF on a background thread so the window stays responsive.
            var customer = CustomerBox.Text; var number = NumberBox.Text; var password = PasswordBox.Text; var watermark = WatermarkCheck.IsChecked == true;
            var lines = _items.Where(i => !string.IsNullOrWhiteSpace(i.Description)).ToList();
            var path = dialog.FileName;

            CreateButton.IsEnabled = false; StatusText.Text = "Creating PDF…";
            try
            {
                int pages = await Task.Run(() =>
                {
                    var doc = InvoiceDocument.Create(customer, number, lines, watermark);
                    if (!string.IsNullOrEmpty(password)) doc.WithPassword(password);
                    doc.GeneratePdf(path);
                    return doc.PageCount;
                });
                StatusText.Text = $"Saved {pages} page(s).";
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });   // open in the default PDF viewer
            }
            catch (Exception ex)
            {
                StatusText.Text = "";
                MessageBox.Show(this, ex.Message, "Could not create the PDF", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally { CreateButton.IsEnabled = true; }
        }
    }
}
