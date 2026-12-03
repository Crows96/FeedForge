namespace FeedForge;

/// <summary>Небольшой диалог для ввода одной строки (название списка). validate возвращает текст ошибки или null.</summary>
public sealed class TextPromptDialog : Form
{
    private readonly TextBox txt = new() { Width = 380 };
    private readonly Label lblError = new() { AutoSize = true, ForeColor = Color.Firebrick, MaximumSize = new Size(380, 0) };
    private readonly Func<string, string?>? validate;

    public string Value => txt.Text.Trim();

    public TextPromptDialog(string title, string prompt, string initial, Func<string, string?>? validate = null)
    {
        Icon = AppIcon.Get();
        this.validate = validate;
        Text = title;
        Font = new Font("Segoe UI", 9F);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        txt.Text = initial;

        var panel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Padding = new Padding(14)
        };
        panel.Controls.Add(new Label { Text = prompt, AutoSize = true, Margin = new Padding(3, 0, 3, 6) });
        panel.Controls.Add(txt);
        panel.Controls.Add(lblError);

        var btnOk = new Button { Text = "OK", Width = 100 };
        var btnCancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Width = 100 };
        btnOk.Click += (_, _) => TryAccept();
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 8, 0, 0) };
        buttons.Controls.AddRange(new Control[] { btnOk, btnCancel });
        panel.Controls.Add(buttons);

        Controls.Add(panel);
        AcceptButton = btnOk;
        CancelButton = btnCancel;
        Shown += (_, _) => { txt.Focus(); txt.SelectAll(); };
    }

    private void TryAccept()
    {
        string v = Value;
        if (v.Length == 0) { lblError.Text = "Введите название."; return; }
        string? err = validate?.Invoke(v);
        if (err != null) { lblError.Text = err; return; }
        DialogResult = DialogResult.OK;
    }
}

public enum DeleteChoice { Cancel, RemoveFromList, DeleteFully }

/// <summary>
/// Удаление сети. Если открыт список и сеть в нём состоит — предлагаем «убрать из списка» (безопасно)
/// или «удалить совсем». В режиме «Все сети» — только полное удаление.
/// </summary>
public sealed class DeleteNetworkDialog : Form
{
    private const int ContentWidth = 470;

    public DeleteChoice Choice { get; private set; } = DeleteChoice.Cancel;

    /// <param name="listName">Название открытого списка, если сеть в нём состоит; иначе null.</param>
    /// <param name="memberOf">Названия всех списков сети через запятую (может быть пустой).</param>
    public DeleteNetworkDialog(string networkName, string? listName, string memberOf)
    {
        Icon = AppIcon.Get();
        Text = "Удаление сети";
        Font = new Font("Segoe UI", 9F);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var panel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Padding = new Padding(16)
        };
        panel.Controls.Add(new Label
        {
            Text = listName != null ? $"Что сделать с сетью «{networkName}»?" : $"Удалить сеть «{networkName}»?",
            AutoSize = true, MaximumSize = new Size(ContentWidth, 0),
            Font = new Font("Segoe UI", 11F, FontStyle.Bold), Margin = new Padding(3, 0, 3, 10)
        });

        var btnCancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Width = 110 };
        Button first;
        if (listName != null)
        {
            first = AddOption(panel, $"Убрать из списка «{listName}»",
                "Сеть останется в программе и во всех остальных списках, ничего не потеряется.",
                DeleteChoice.RemoveFromList);
            AddOption(panel, "Удалить из программы совсем",
                "Пропадут настройки сети, источники и история запусков, и сеть исчезнет из всех списков. " +
                "Готовые файлы результатов на диске останутся.",
                DeleteChoice.DeleteFully);
            AcceptButton = first;   // Enter выбирает безопасный вариант
        }
        else
        {
            if (memberOf.Length > 0)
                panel.Controls.Add(new Label
                {
                    Text = $"Сеть состоит в списках: {memberOf}.", AutoSize = true,
                    MaximumSize = new Size(ContentWidth, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 8)
                });
            AddOption(panel, "Удалить сеть",
                "Пропадут настройки сети, источники и история запусков. Готовые файлы результатов на диске останутся.",
                DeleteChoice.DeleteFully);
            AcceptButton = btnCancel;   // Enter не должен удалять
        }

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Width = ContentWidth, Margin = new Padding(0, 6, 0, 0) };
        buttons.Controls.Add(btnCancel);
        panel.Controls.Add(buttons);

        Controls.Add(panel);
        CancelButton = btnCancel;
    }

    private Button AddOption(FlowLayoutPanel panel, string title, string description, DeleteChoice choice)
    {
        var btn = new Button
        {
            Text = title, Width = ContentWidth, Height = 34, TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 0, 0), Margin = new Padding(3, 2, 3, 0)
        };
        btn.Click += (_, _) =>
        {
            Choice = choice;
            DialogResult = DialogResult.OK;
        };
        panel.Controls.Add(btn);
        panel.Controls.Add(new Label
        {
            Text = description, AutoSize = true, MaximumSize = new Size(ContentWidth, 0),
            ForeColor = SystemColors.GrayText, Margin = new Padding(8, 0, 3, 10)
        });
        return btn;
    }
}
