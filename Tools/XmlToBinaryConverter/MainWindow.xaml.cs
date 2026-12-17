using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using XmlToBinaryConverter.Services;

namespace XmlToBinaryConverter;

/// <summary>
///     Main application window for the XML to Binary Converter tool.
/// </summary>
public partial class MainWindow
{
    private bool _isConverting;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MainWindow" /> class.
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        Application.Current.Shutdown();
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        var aboutWindow = new AboutWindow
        {
            Owner = this
        };
        aboutWindow.ShowDialog();
    }

    private void ConversionTypeComboBox_SelectionChanged(object sender,
        SelectionChangedEventArgs e)
    {
        // Check if the controls are initialized yet
        if (InputFilePathTextBox == null || OutputFilePathTextBox == null || StatusMessageTextBlock == null)
            return;

        // Clear paths when switching conversion type
        InputFilePathTextBox.Text = "";
        OutputFilePathTextBox.Text = "";
        StatusMessageTextBlock.Text = "Ready to convert";
    }

    private void BrowseInput_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog();
        var conversionType = (ConversionTypeComboBox.SelectedItem as ComboBoxItem)?.Content
            .ToString();

        dialog.Filter = string.Equals(conversionType, "XML to Binary", StringComparison.Ordinal)
            ? "XML files (*.xml)|*.xml|All files (*.*)|*.*"
            : "DAT files (*.dat)|*.dat|All files (*.*)|*.*";

        if (dialog.ShowDialog() != true) return;

        InputFilePathTextBox.Text = dialog.FileName;

        // Suggest an output filename based on input file
        var directory = Path.GetDirectoryName(dialog.FileName);
        var filename = Path.GetFileNameWithoutExtension(dialog.FileName);
        var extension = string.Equals(conversionType, "XML to Binary", StringComparison.Ordinal) ? ".dat" : ".xml";

        if (directory != null) OutputFilePathTextBox.Text = Path.Combine(directory, filename + extension);
    }

    private void BrowseOutput_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog();
        var conversionType = (ConversionTypeComboBox.SelectedItem as ComboBoxItem)?.Content
            .ToString();

        if (string.Equals(conversionType, "XML to Binary", StringComparison.Ordinal))
        {
            dialog.Filter = "DAT files (*.dat)|*.dat|All files (*.*)|*.*";
            dialog.DefaultExt = ".dat";
        }
        else
        {
            dialog.Filter = "XML files (*.xml)|*.xml|All files (*.*)|*.*";
            dialog.DefaultExt = ".xml";
        }

        // Set initial directory and filename if we have input file
        if (!string.IsNullOrEmpty(InputFilePathTextBox.Text))
        {
            dialog.InitialDirectory = Path.GetDirectoryName(InputFilePathTextBox.Text);
            dialog.FileName = Path.GetFileNameWithoutExtension(InputFilePathTextBox.Text) +
                              (string.Equals(conversionType, "XML to Binary", StringComparison.Ordinal)
                                  ? ".dat"
                                  : ".xml");
        }

        if (dialog.ShowDialog() == true) OutputFilePathTextBox.Text = dialog.FileName;
    }

    private async void Convert_ClickAsync(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_isConverting) return;

            if (string.IsNullOrEmpty(InputFilePathTextBox.Text) ||
                string.IsNullOrEmpty(OutputFilePathTextBox.Text) ||
                !File.Exists(InputFilePathTextBox.Text))
            {
                MessageBox.Show("Please select valid input and output files.", "Invalid Files", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                _isConverting = true;
                ProcessingIndicator.Visibility = Visibility.Visible;
                ConvertButton.IsEnabled = false;

                StatusMessageTextBlock.Text = "Reading XML file...";

                var conversionType = (ConversionTypeComboBox.SelectedItem as ComboBoxItem)
                    ?.Content.ToString();

                // Create a progress reporter to update status
                var progress = new Progress<string>(status => StatusMessageTextBlock.Text = status);

                // Start the conversion based on the type
                if (string.Equals(conversionType, "XML to Binary", StringComparison.Ordinal))
                {
                    await ConverterService.ConvertXmlToBinaryAsync(InputFilePathTextBox.Text,
                        OutputFilePathTextBox.Text, progress);
                }
                else
                {
                    await ConverterService.ConvertBinaryToXmlAsync(InputFilePathTextBox.Text,
                        OutputFilePathTextBox.Text, progress);
                }

                // Show success message
                MessageBox.Show($"Conversion completed successfully!\nOutput file: {OutputFilePathTextBox.Text}",
                    "Success", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StatusMessageTextBlock.Text = "Error occurred during conversion";

                // Invalid/malformed input files and file-system conditions are expected user
                // conditions; log each failure once, reserving Error for genuine defects.
                if (ex is InvalidOperationException or IOException or UnauthorizedAccessException
                    or ArgumentException or MessagePack.MessagePackSerializationException
                    or System.Xml.XmlException)
                {
                    Log.Information(ex, "Conversion failed due to invalid input or filesystem condition");
                }
                else
                {
                    Log.Error(ex, "XML/binary conversion failed");
                }

                // Ask user if they want to see the exception details.
                var result = MessageBox.Show(
                    $"An error occurred during conversion:\n{ex.Message}\n\nWould you like to view the detailed error?",
                    "Error", MessageBoxButton.YesNo, MessageBoxImage.Error);

                if (result == MessageBoxResult.Yes)
                    MessageBox.Show(ex.ToString(), "Error Details", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            finally
            {
                _isConverting = false;
                ProcessingIndicator.Visibility = Visibility.Collapsed;
                ConvertButton.IsEnabled = true;
                Mouse.OverrideCursor = null;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Unhandled error in the conversion window");
        }
    }
}