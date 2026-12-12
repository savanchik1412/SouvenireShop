using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Win32;

namespace ServiceDeskWpf;

internal record Ticket(int Id, string Item, string Owner, DateTime Due, string Status);

internal record ReadResult(List<Ticket> Tickets, List<string> Warnings);

internal static class TestData
{
    public static List<Ticket> Create(DateTime today) =>
    [
        new Ticket(101, "Партия А", "Мастер А", today.AddDays(-2), "Открыта"),
        new Ticket(102, "Партия Б", "Мастер Б", today.AddDays(-1), "Завершена")
    ];

    public static int CountOverdue(IEnumerable<Ticket> tickets, DateTime today) =>
        tickets.Count(t => t.Status != "Завершена" && t.Due.Date < today.Date);
}

internal static class CsvStore
{
    private const string Header = "Id; Item; Owner; Due; Status";
    private static readonly string[] Required = ["Id", "Item", "Owner", "Due", "Status"];

    public static ReadResult Read(string path)
    {
        var tickets = new List<Ticket>();
        var warnings = new List<string>();
        var lines = File.ReadAllLines(path, Encoding.UTF8);

        if (lines.Length == 0)
            throw new InvalidDataException($"Неверный заголовок CSV. Ожидался: {Header}");

        var cols = lines[0].TrimStart('\uFEFF').Split(';')
            .Select((name, idx) => (Name: name.Trim(), Index: idx)).ToArray();

        if (cols.Length != 5 || cols.Any(c => string.IsNullOrEmpty(c.Name)) ||
            cols.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 5 ||
            Required.Any(r => !cols.Any(c => string.Equals(c.Name, r, StringComparison.OrdinalIgnoreCase))))
            throw new InvalidDataException($"Неверный заголовок CSV. Ожидался: {Header}");

        int iId = cols.First(c => c.Name.Equals("Id", StringComparison.OrdinalIgnoreCase)).Index;
        int iItem = cols.First(c => c.Name.Equals("Item", StringComparison.OrdinalIgnoreCase)).Index;
        int iOwner = cols.First(c => c.Name.Equals("Owner", StringComparison.OrdinalIgnoreCase)).Index;
        int iDue = cols.First(c => c.Name.Equals("Due", StringComparison.OrdinalIgnoreCase)).Index;
        int iStatus = cols.First(c => c.Name.Equals("Status", StringComparison.OrdinalIgnoreCase)).Index;

        for (int i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;

            var cells = lines[i].Split(';').Select(c => c.Trim()).ToArray();
            if (cells.Length != 5)
            {
                warnings.Add($"Строка {i + 1}: ожидалось 5 полей, получено {cells.Length}.");
                continue;
            }

            if (!int.TryParse(cells[iId], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
            {
                warnings.Add($"Строка {i + 1}: некорректный Id \"{cells[iId]}\".");
                continue;
            }

            if (string.IsNullOrWhiteSpace(cells[iItem]) || string.IsNullOrWhiteSpace(cells[iOwner]) || string.IsNullOrWhiteSpace(cells[iStatus]))
            {
                warnings.Add($"Строка {i + 1}: пустое обязательное текстовое поле.");
                continue;
            }

            if (!DateTime.TryParseExact(cells[iDue], "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime due))
            {
                warnings.Add($"Строка {i + 1}: некорректная дата \"{cells[iDue]}\" (ожидается dd.MM.yyyy).");
                continue;
            }

            tickets.Add(new Ticket(id, cells[iItem], cells[iOwner], due.Date, cells[iStatus]));
        }

        return new ReadResult(tickets, warnings);
    }

    public static void Write(string path, IEnumerable<Ticket> rows)
    {
        var lines = new List<string> { Header };
        foreach (var t in rows)
        {
            ValidateField(t.Item, nameof(t.Item));
            ValidateField(t.Owner, nameof(t.Owner));
            ValidateField(t.Status, nameof(t.Status));

            lines.Add($"{t.Id.ToString(CultureInfo.InvariantCulture)}; {t.Item}; {t.Owner}; {t.Due.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}; {t.Status}");
        }

        File.WriteAllLines(path, lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static void ValidateField(string value, string fieldName)
    {
        if (value.Contains(';') || value.Contains('\n') || value.Contains('\r'))
            throw new InvalidOperationException($"Поле {fieldName} содержит недопустимый символ (; или перенос строки).");
    }

    public static int CountOverdue(IEnumerable<Ticket> rows, DateTime today) =>
        rows.Count(t => t.Status != "Завершена" && t.Due.Date < today.Date);
}

public partial class MainWindow : Window
{
    private List<Ticket> tickets = new();
    private DateTime CheckDate => ControlDate.SelectedDate!.Value.Date;

    public MainWindow(string? demoPath = null, DateTime? checkDate = null)
    {
        InitializeComponent();
        ControlDate.SelectedDate = checkDate ?? new DateTime(2026, 10, 1);
        if (demoPath != null) Loaded += (_, _) =>
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                new Action(() => LoadCsv(demoPath)));
    }

    private void ControlDate_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (ControlDate.SelectedDate is null)
            ControlDate.SelectedDate = new DateTime(2026, 10, 1);
    }

    private void LoadTestData_Click(object sender, RoutedEventArgs e) => LoadTestData();

    private void LoadTestData()
    {
        tickets = TestData.Create(CheckDate);
        TicketsGrid.ItemsSource = tickets.ToList();
        StatusText.Text = $"Тестовых записей: {tickets.Count}";
    }

    private void OpenCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "CSV (*.csv)|*.csv" };
        if (dialog.ShowDialog() == true) LoadCsv(dialog.FileName);
    }

    private void LoadCsv(string path)
    {
        try
        {
            var result = CsvStore.Read(path);
            tickets = result.Tickets;
            TicketsGrid.ItemsSource = tickets.ToList();
            StatusText.Text = $"Загружено: {tickets.Count}; пропущено: {result.Warnings.Count}";

            if (result.Warnings.Count > 0)
            {
                MessageBox.Show(string.Join(Environment.NewLine, result.Warnings),
                    "Предупреждения при чтении CSV", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Ошибка импорта"); }
    }

    private void SaveCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "export.csv" };
        if (dialog.ShowDialog() != true) return;
        try { CsvStore.Write(dialog.FileName, tickets); StatusText.Text = "Файл сохранён"; }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Ошибка экспорта"); }
    }

    private void CountOverdue_Click(object sender, RoutedEventArgs e) =>
        StatusText.Text = $"Просрочено: {CsvStore.CountOverdue(tickets, CheckDate)}";
}