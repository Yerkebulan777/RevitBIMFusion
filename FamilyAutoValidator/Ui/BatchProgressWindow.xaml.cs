using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace FamilyAutoValidator.Ui;

/// <summary>Немодальное окно прогресса пакетной проверки; обновляется между файлами.</summary>
internal sealed partial class BatchProgressWindow : Window
{
    public BatchProgressWindow(int total)
    {
        InitializeComponent();
        Progress.Maximum = total;
    }

    public void Update(string modelFilePath, int index, int total)
    {
        Progress.Maximum = total;
        Progress.Value = index;
        CurrentFile.Text = Path.GetFileName(modelFilePath);
        Counter.Text = $"Проверено {index} из {total}.";
        // Синхронный батч занимает поток; очередь фонового приоритета перерисовывает окно между файлами.
        Dispatcher.Invoke(DispatcherPriority.Background, () => { });
    }
}
