using VMap.Services;

namespace VMap.SelfTest;

/// <summary>Scripted dialog answers for selftests; records everything that was asked.</summary>
public sealed class TestDialogService : IDialogService
{
    public Queue<string?> OpenAnswers { get; } = new();
    public Queue<string?> SaveAnswers { get; } = new();
    public Queue<bool> ConfirmAnswers { get; } = new();
    public Queue<string?> CsvAnswers { get; } = new();
    public Queue<int> ChoiceAnswers { get; } = new();
    public Queue<string?> DocxAnswers { get; } = new();
    public List<string> Asked { get; } = [];
    public List<string> Informed { get; } = [];
    public List<string> Urls { get; } = [];

    public string? OpenXlsx(string? initialFolder) => OpenAnswers.Count > 0 ? OpenAnswers.Dequeue() : null;

    public string? SaveDocx(string? initialFolder, string defaultName)
    {
        Asked.Add("save docx:" + defaultName);
        return DocxAnswers.Count > 0 ? DocxAnswers.Dequeue() : null;
    }

    public string? OpenCsv(string? initialFolder)
    {
        Asked.Add("open csv");
        return CsvAnswers.Count > 0 ? CsvAnswers.Dequeue() : null;
    }

    /// <summary>Cancel (-1) unless an answer was queued.</summary>
    public int Choose(string caption, params string[] options)
    {
        Asked.Add($"{caption}: {string.Join("|", options)}");
        return ChoiceAnswers.Count > 0 ? ChoiceAnswers.Dequeue() : -1;
    }

    public string? SaveXlsx(string? initialFolder, string defaultName)
    {
        Asked.Add("save:" + defaultName);
        return SaveAnswers.Count > 0 ? SaveAnswers.Dequeue() : null;
    }

    /// <summary>Yes unless an answer was queued.</summary>
    public bool Confirm(string text, string caption)
    {
        Asked.Add($"{caption}: {text}");
        return ConfirmAnswers.Count == 0 || ConfirmAnswers.Dequeue();
    }

    public void Inform(string text, string caption) => Informed.Add($"{caption}: {text}");

    public void OpenUrl(string url) => Urls.Add(url);

    /// <summary>Scripted answers are instant; tests can stage a modal operation.</summary>
    public bool IsShowing { get; set; }
}

public sealed class TestClipboardService : IClipboardService
{
    public string? Text { get; set; }

    /// <summary>What "the clipboard" holds for an image paste.</summary>
    public System.Windows.IDataObject? Data { get; set; }

    public string? GetText() => Text;
    public void SetText(string text) => Text = text;
    public Imaging.ImageInput? GetImage() => Data is null ? null : Imaging.ImageInputReader.ReadClipboard(Data);
}
