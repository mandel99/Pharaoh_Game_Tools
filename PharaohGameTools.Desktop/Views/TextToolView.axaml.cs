using Avalonia.Controls;
using Avalonia.Interactivity;
using PharaohGameTools.Core;
using PharaohGameTools.Desktop.Infrastructure;
using System.Text;

namespace PharaohGameTools.Desktop.Views;

public partial class TextToolView : UserControl
{
    private const string TextSourceFormatTxt = "txt";
    private const string TextSourceFormatEng = "eng";

    // Same order as the items of EncodingComboBox.
    private static readonly string[] EncodingKeys =
    {
        "auto", "Windows-1252", "Windows-1250", "Windows-1251", "Windows-1253", "CP949", "Shift_JIS", "c3-tc", "c3-sc"
    };

    private string? _sourcePath;
    private string _sourceFormat = TextSourceFormatTxt;
    private string _resolvedEncodingName = "windows-1252";
    private string? _loadedEngEncodingName;
    private string _loadedSourceText = string.Empty;
    private string _originalText = string.Empty;
    private byte[]? _originalBytes;
    private bool _sourceWasEng;
    private bool _suppressDirtyTracking;
    private bool _isLoading;

    public TextToolView()
    {
        InitializeComponent();
        StatusBanner.Set(StatusSeverity.Informational, "Ready", "Open a TXT or ENG file to start editing.");
    }

    public async Task PromptOpenAsync()
    {
        string? path = await FilePickers.OpenFileAsync(this, "Open TXT / ENG", new FileFilter("Text resources", ".txt", ".eng"));
        if (path != null)
        {
            await OpenTextToolFileAsync(path);
        }
    }

    public async Task PromptSaveTxtAsync()
    {
        if (!EditorTextBox.IsEnabled)
        {
            return;
        }

        string currentText = EditorTextBox.Text ?? string.Empty;
        string encodingKey = GetSelectedTextEncodingKey();
        string resolvedEncodingName = GetResolvedTextEncodingName(encodingKey);
        await SaveTextToolOutputAsync(
            ".txt",
            "Save TXT",
            TextSourceFormatTxt,
            () => EncodeTextToolTxt(currentText, encodingKey),
            fileName => $"Saved TXT: {fileName} ({resolvedEncodingName})",
            () => _resolvedEncodingName = resolvedEncodingName);
    }

    public async Task PromptSaveEngAsync()
    {
        if (!EditorTextBox.IsEnabled)
        {
            return;
        }

        string currentText = EditorTextBox.Text ?? string.Empty;
        string selectedEncoding = GetSelectedEngEncodingName(GetSelectedTextEncodingKey());
        string sourceText = GetEffectiveEngSourceText(currentText);
        await SaveTextToolOutputAsync(
            ".eng",
            "Save ENG",
            TextSourceFormatEng,
            () => GetTextToolEngOutputBytes(sourceText, selectedEncoding),
            fileName => $"Saved ENG: {fileName} ({selectedEncoding})",
            () =>
            {
                _loadedEngEncodingName = selectedEncoding;
                _loadedSourceText = sourceText;
            },
            sourceText);
    }

    public async Task PromptSaveUsingSourceFormatAsync()
    {
        if (!EditorTextBox.IsEnabled)
        {
            return;
        }

        if (string.Equals(_sourceFormat, TextSourceFormatEng, StringComparison.OrdinalIgnoreCase))
        {
            await PromptSaveEngAsync();
        }
        else
        {
            await PromptSaveTxtAsync();
        }
    }

    public bool HasUnsavedDocumentChanges()
    {
        return EditorTextBox.IsEnabled
            && !string.Equals(EditorTextBox.Text ?? string.Empty, _originalText, StringComparison.Ordinal);
    }

    private async void OpenButton_Click(object? sender, RoutedEventArgs e) => await PromptOpenAsync();

    private async void SaveTxtButton_Click(object? sender, RoutedEventArgs e) => await PromptSaveTxtAsync();

    private async void SaveEngButton_Click(object? sender, RoutedEventArgs e) => await PromptSaveEngAsync();

    private async void EncodingComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || string.IsNullOrWhiteSpace(_sourcePath) || !File.Exists(_sourcePath))
        {
            return;
        }

        if (HasUnsavedDocumentChanges())
        {
            DialogResult answer = await Dialogs.AskAsync(
                this,
                "Change Encoding",
                "Changing the encoding reloads the file from disk and discards your edits. Continue?",
                "Reload");
            if (answer != DialogResult.Primary)
            {
                return;
            }
        }

        await OpenTextToolFileAsync(_sourcePath);
    }

    private void EditorTextBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        if (!EditorTextBox.IsEnabled || _suppressDirtyTracking)
        {
            return;
        }

        UpdateDirtyStatus();
    }

    private async Task OpenTextToolFileAsync(string fileName)
    {
        _isLoading = true;
        try
        {
            bool reloading = string.Equals(_sourcePath, fileName, StringComparison.OrdinalIgnoreCase);
            SetBusy(reloading ? "Applying encoding..." : "Loading text file...", "Loading text resource...");
            string encodingKey = GetSelectedTextEncodingKey();
            string selectedEncoding = GetSelectedEngEncodingName(encodingKey);

            (string editorText, byte[] bytes, string sourceFormat) = await Task.Run(() =>
            {
                byte[] data = File.ReadAllBytes(fileName);
                string format = DetermineTextSourceFormat(fileName, data);
                string text = string.Equals(format, TextSourceFormatEng, StringComparison.OrdinalIgnoreCase)
                    ? TextEngConverter.ConvertEngToTxt(data, selectedEncoding)
                    : DecodeTextToolTxt(data, encodingKey);
                return (text, data, format);
            });

            _sourcePath = fileName;
            _sourceFormat = sourceFormat;
            _sourceWasEng = string.Equals(_sourceFormat, TextSourceFormatEng, StringComparison.OrdinalIgnoreCase);
            _resolvedEncodingName = GetResolvedTextEncodingName(encodingKey);
            _loadedEngEncodingName = selectedEncoding;
            _loadedSourceText = editorText;
            _originalBytes = (byte[])bytes.Clone();

            _suppressDirtyTracking = true;
            try
            {
                EditorTextBox.Text = editorText;
                _originalText = EditorTextBox.Text ?? string.Empty;
                EditorTextBox.IsEnabled = true;
                EditorTextBox.CaretIndex = 0;
            }
            finally
            {
                _suppressDirtyTracking = false;
            }

            SaveTxtButton.IsEnabled = true;
            SaveEngButton.IsEnabled = true;
            UpdateReadyStatus();
        }
        catch (Exception ex)
        {
            StatusBanner.Set(StatusSeverity.Error, "Error", "Text load failed.");
            await Dialogs.ShowMessageAsync(this, "Text Tool", ex.Message);
        }
        finally
        {
            _isLoading = false;
        }
    }

    private async Task SaveTextToolOutputAsync(
        string extension,
        string title,
        string savedFormat,
        Func<byte[]> outputFactory,
        Func<string, string> successMessageFactory,
        Action? onSaved = null,
        string? validationText = null)
    {
        string currentText = validationText ?? EditorTextBox.Text ?? string.Empty;
        if (string.Equals(savedFormat, TextSourceFormatEng, StringComparison.OrdinalIgnoreCase)
            && !TextEngConverter.TryValidateTxtStructure(currentText, out string? validationError))
        {
            await Dialogs.ShowMessageAsync(
                this,
                "Invalid Text Format",
                "The current text is not in the expected Pharaoh text format."
                + Environment.NewLine + Environment.NewLine
                + validationError);
            return;
        }

        string baseName = string.IsNullOrWhiteSpace(_sourcePath) ? "converted" : Path.GetFileNameWithoutExtension(_sourcePath);
        string? path = await FilePickers.SaveFileAsync(this, title, baseName + extension, new FileFilter(title.Replace("Save ", string.Empty) + " file", extension));
        if (path == null)
        {
            return;
        }

        try
        {
            string fileName = Path.GetFileName(path);
            SetBusy($"Saving {fileName}...", "Writing output file...");
            byte[] outputBytes = await Task.Run(outputFactory);
            await File.WriteAllBytesAsync(path, outputBytes);
            MarkTextToolSaved(savedFormat, outputBytes);
            onSaved?.Invoke();
            StatusBanner.Set(StatusSeverity.Success, "Ready", successMessageFactory(fileName));
        }
        catch (Exception ex)
        {
            StatusBanner.Set(StatusSeverity.Error, "Error", title + " failed.");
            await Dialogs.ShowMessageAsync(this, title + " Failed", ex.Message);
        }
    }

    private void SetBusy(string title, string message)
    {
        StatusBanner.Set(StatusSeverity.Informational, title, message);
    }

    private void UpdateReadyStatus()
    {
        string fileName = string.IsNullOrWhiteSpace(_sourcePath) ? "No file" : Path.GetFileName(_sourcePath);
        string kind = _sourceWasEng ? $"ENG, {GetSelectedEngEncodingName(GetSelectedTextEncodingKey())}" : _resolvedEncodingName;
        StatusBanner.Set(StatusSeverity.Success, "Ready", $"Loaded: {fileName} ({kind})");
    }

    private void UpdateDirtyStatus()
    {
        if (HasUnsavedDocumentChanges())
        {
            if (StatusBanner.Severity != StatusSeverity.Warning)
            {
                StatusBanner.Set(StatusSeverity.Warning, "Unsaved changes", "The editor content differs from the loaded source.");
            }
        }
        else
        {
            UpdateReadyStatus();
        }
    }

    private static Encoding GetEncoding(string key)
    {
        return key switch
        {
            "Windows-1250" => Encoding.GetEncoding(1250),
            "Windows-1251" => Encoding.GetEncoding(1251),
            "Windows-1253" => Encoding.GetEncoding(1253),
            "CP949" => Encoding.GetEncoding(949),
            "Shift_JIS" => Encoding.GetEncoding(932),
            "c3-tc" => Encoding.GetEncoding(950),
            "c3-sc" => Encoding.GetEncoding(936),
            _ => Encoding.GetEncoding(1252)
        };
    }

    private static string GetResolvedTextEncodingName(string key)
    {
        return key switch
        {
            "Windows-1250" => "windows-1250",
            "Windows-1251" => "windows-1251",
            "Windows-1253" => "windows-1253",
            "CP949" => "cp949",
            "Shift_JIS" => "shift_jis",
            "c3-tc" => "c3-tc",
            "c3-sc" => "c3-sc",
            _ => "windows-1252"
        };
    }

    private static string DecodeTextToolTxt(byte[] bytes, string encodingKey)
    {
        Encoding encoding = GetEncoding(encodingKey);
        byte[] preamble = encoding.GetPreamble();
        int offset = preamble.Length > 0 && bytes.AsSpan().StartsWith(preamble) ? preamble.Length : 0;
        return encoding.GetString(bytes, offset, bytes.Length - offset);
    }

    private static byte[] EncodeTextToolTxt(string text, string key)
    {
        Encoding encoding = GetEncoding(key);
        byte[] preamble = encoding.GetPreamble();
        byte[] payload = encoding.GetBytes(text);
        return preamble.Length == 0 ? payload : preamble.Concat(payload).ToArray();
    }

    private string GetSelectedTextEncodingKey()
    {
        int index = EncodingComboBox.SelectedIndex;
        return index >= 0 && index < EncodingKeys.Length ? EncodingKeys[index] : "auto";
    }

    private static string GetSelectedEngEncodingName(string key)
    {
        return key == "auto" ? "Windows-1252" : key;
    }

    private byte[] GetTextToolEngOutputBytes(string currentText, string selectedEncoding)
    {
        if (_sourceWasEng
            && _originalBytes != null
            && string.Equals(currentText, _originalText, StringComparison.Ordinal)
            && string.Equals(selectedEncoding, _loadedEngEncodingName, StringComparison.OrdinalIgnoreCase))
        {
            return (byte[])_originalBytes.Clone();
        }

        return TextEngConverter.ConvertTxtToEng(currentText, selectedEncoding);
    }

    private string GetEffectiveEngSourceText(string currentText)
    {
        if (!_sourceWasEng
            && string.Equals(_sourceFormat, TextSourceFormatTxt, StringComparison.OrdinalIgnoreCase)
            && string.Equals(currentText, _originalText, StringComparison.Ordinal))
        {
            string? reloadedText = TryReloadCurrentTxtSourceText();
            if (!string.IsNullOrEmpty(reloadedText))
            {
                return reloadedText;
            }

            if (!string.IsNullOrEmpty(_loadedSourceText))
            {
                return _loadedSourceText;
            }
        }

        return currentText;
    }

    private string? TryReloadCurrentTxtSourceText()
    {
        if (string.IsNullOrWhiteSpace(_sourcePath)
            || !File.Exists(_sourcePath)
            || !string.Equals(Path.GetExtension(_sourcePath), ".txt", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return DecodeTextToolTxt(File.ReadAllBytes(_sourcePath), GetSelectedTextEncodingKey());
    }

    private static string DetermineTextSourceFormat(string fileName, byte[] bytes)
    {
        string extension = Path.GetExtension(fileName);
        bool isEng = string.Equals(extension, ".eng", StringComparison.OrdinalIgnoreCase)
            || (!string.Equals(extension, ".txt", StringComparison.OrdinalIgnoreCase)
                && TextEngConverter.DetermineEngFileType(bytes) != EngFileType.Unknown);
        return isEng ? TextSourceFormatEng : TextSourceFormatTxt;
    }

    private void MarkTextToolSaved(string savedFormat, byte[] outputBytes)
    {
        _originalText = EditorTextBox.Text ?? string.Empty;
        _sourceFormat = savedFormat;
        _sourceWasEng = string.Equals(_sourceFormat, TextSourceFormatEng, StringComparison.OrdinalIgnoreCase);
        _loadedSourceText = _originalText;
        _originalBytes = (byte[])outputBytes.Clone();
        if (_sourceWasEng)
        {
            _loadedEngEncodingName = GetSelectedEngEncodingName(GetSelectedTextEncodingKey());
        }
    }
}
