using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using PravVyd.Infrastructure;
using PravVyd.Settings;

namespace PravVyd.Ui;

public partial class TextReviewWindow : Window
{
    private readonly WordDictionary _dictionary;
    private readonly Func<WritingMode> _mode;
    private readonly Action<IntPtr> _excludeWindow;
    private readonly Func<string, bool> _copy;
    private readonly SemaphoreSlim _serial = new(1);
    private readonly SolidColorBrush _highlight = new(Color.FromRgb(191, 240, 219));
    private CancellationTokenSource? _pending;
    private RussianTextReview? _review;
    private bool _extended, _closed;
    private string? _ready;

    internal TextReviewWindow(WordDictionary dictionary, Func<WritingMode> mode,
        Action<IntPtr> excludeWindow, Func<string, bool> copy)
    {
        _dictionary = dictionary;
        _mode = mode;
        _excludeWindow = excludeWindow;
        _copy = copy;
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Loaded += (_, _) => { Original.Focus(); Recheck(); };
        Activated += (_, _) =>
        {
            if (IsLoaded && _extended != (_mode() == WritingMode.Extended)) Recheck();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _excludeWindow(new WindowInteropHelper(this).Handle);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _pending?.Cancel();
        _excludeWindow(IntPtr.Zero);
        base.OnClosed(e);
    }

    private void Original_Changed(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) Recheck();
    }

    private void Complete_Click(object sender, RoutedEventArgs e) => Recheck();

    private async void Recheck()
    {
        _pending?.Cancel();
        _ready = null;
        Copy.IsEnabled = false;
        Copy.Content = "Скопировать";
        string text = Original.Text;
        bool complete = Complete.IsChecked == true;
        bool empty = string.IsNullOrWhiteSpace(text);
        bool tooLong = text.Length > RussianTextReview.MaxLength;
        _extended = _mode() == WritingMode.Extended;
        bool useModel = _extended;
        Counter.Text = $"{text.Length:N0} / {RussianTextReview.MaxLength:N0}";
        Example.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Hint.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = Visibility.Visible;
        Lines.Inlines.Clear();
        if (empty || tooLong)
        {
            Status.Text = tooLong ? "Проверьте текст по частям" :
                useModel ? "Модель и правила" : "Проверка по правилам";
            Empty.Text = tooLong ? "Можно проверить до 6 000 знаков за раз. Оригинал сохранён в этом окне."
                : "Здесь появится исправленный текст.";
            return;
        }

        Empty.Text = "Проверяю…";
        Status.Text = "Проверка на этом компьютере";
        using var pending = _pending = new CancellationTokenSource();
        var token = pending.Token;
        try
        {
            await Task.Delay(240, token);
            await _serial.WaitAsync(token);
            string result;
            try
            {
                var review = useModel ? _review ??= new RussianTextReview(_dictionary, true) :
                    new RussianTextReview(_dictionary, false);
                result = await Task.Run(() => review.Check(text, complete, token), token);
            }
            finally { _serial.Release(); }
            if (_closed || token.IsCancellationRequested) return;

            ShowResult(text, result);
            _ready = result;
            Copy.IsEnabled = true;
            Empty.Visibility = Visibility.Collapsed;
            Status.Text = useModel && _review?.ModelFailed == true ? "Модель недоступна. Сработали правила" :
                result == text ? "Предложений нет" : "Проверьте выделенные места";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (_closed || token.IsCancellationRequested) return;
            Status.Text = "Проверка не завершена";
            Empty.Text = "Не удалось проверить текст. Измените его или попробуйте меньший фрагмент.";
        }
        finally
        {
            if (_pending == pending) _pending = null;
        }
    }

    private void ShowResult(string source, string result)
    {
        Lines.Inlines.Clear();
        // В RichTextBox попадает только буквальный текст, в том числе при вставке разметки.
        foreach (var (start, length, changed) in ReviewHighlights.Ranges(source, result))
        {
            var run = new Run(result.Substring(start, length));
            if (changed)
            {
                run.Background = _highlight;
                run.FontWeight = FontWeights.SemiBold;
            }
            Lines.Inlines.Add(run);
        }
        Result.ScrollToHome();
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_ready is not { } value) return;
        bool copied = _copy(value);
        Copy.Content = copied ? "Скопировано" : "Скопировать";
        Status.Text = copied ? "Текст в буфере обмена" : "Буфер занят. Попробуйте ещё раз";
    }

    private void Example_Click(object sender, RoutedEventArgs e)
    {
        if (Original.Text.Length > 0) return;
        Original.Text = "привет как дела\r\nпроверь пожалуйста что мы сделали всё правильно\r\nесли хочешь я помогу\r\nмы должен закончить работу в течении недели";
        Original.Focus();
        Original.CaretIndex = Original.Text.Length;
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (AfterPane is null || Status is null) return;
        bool narrow = e.NewSize.Width < 700;
        Layout.Margin = new Thickness(narrow ? 12 : 22);
        TitleBlock.FontSize = narrow ? 21 : 25;
        Gap.Width = new GridLength(narrow ? 0 : 14);
        Right.Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Middle.Height = new GridLength(narrow ? 10 : 0);
        Bottom.Height = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(AfterPane, narrow ? 0 : 2);
        Grid.SetRow(AfterPane, narrow ? 2 : 0);
        Grid.SetColumn(Status, narrow ? 0 : 1);
        Grid.SetRow(Status, narrow ? 1 : 0);
        Grid.SetColumnSpan(Status, narrow ? 2 : 1);
        Status.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        Status.Margin = narrow ? new Thickness(0, 4, 0, 0) : new Thickness(14, 0, 0, 0);
    }
}
