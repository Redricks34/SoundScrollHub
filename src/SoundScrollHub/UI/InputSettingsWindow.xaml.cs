using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SoundScrollHub.Input;
using SoundScrollHub.Settings;

namespace SoundScrollHub.UI;

public partial class InputSettingsWindow : Window
{
    private enum RecordingSlot
    {
        None,
        OpenHotkey,
        RotateLeft,
        RotateRight,
        Confirm
    }

    private readonly bool _isFirstRun;
    private InputControlMode _selectedMode;
    private KeyboardControlBindings _bindings;
    private RecordingSlot _recordingSlot = RecordingSlot.None;

    private static readonly SolidColorBrush AccentBrush = new(System.Windows.Media.Color.FromRgb(0xE5, 0x95, 0x00));
    private static readonly SolidColorBrush HairlineBrush = new(System.Windows.Media.Color.FromArgb(0x1F, 0xED, 0xED, 0xED));
    private static readonly SolidColorBrush CardNormalBrush = new(System.Windows.Media.Color.FromRgb(0x19, 0x19, 0x1B));
    private static readonly SolidColorBrush CardSelectedBrush = new(System.Windows.Media.Color.FromRgb(0x23, 0x23, 0x25));
    private static readonly SolidColorBrush KeycapNormalBrush = new(System.Windows.Media.Color.FromRgb(0x23, 0x23, 0x25));
    private static readonly SolidColorBrush KeycapRecordingBg = new(System.Windows.Media.Color.FromArgb(0x28, 0xE5, 0x95, 0x00));

    public InputControlMode SelectedMode => _selectedMode;
    public KeyboardControlBindings SelectedBindings => _bindings.Clone();

    public InputSettingsWindow(
        InputControlMode currentMode,
        KeyboardControlBindings currentBindings,
        bool isFirstRun = false)
    {
        InitializeComponent();

        _isFirstRun = isFirstRun;
        _selectedMode = currentMode;
        _bindings = currentBindings.Clone();

        if (_isFirstRun)
        {
            HeaderTitleText.Text = "Настройка управления";
            SubtitleText.Text = "Выберите, как будете управлять колесом. Это всегда можно изменить в Настройках.";
            SaveBtn.Content = "Начать";
            CancelBtn.Visibility = Visibility.Collapsed;
            FooterNoteText.Text = "Можно изменить позже в Настройках";
        }
        else
        {
            HeaderTitleText.Text = "Управление";
            SubtitleText.Text = "Переключение режима и настройка клавиш";
            SaveBtn.Content = "Сохранить";
            CancelBtn.Visibility = Visibility.Visible;
            FooterNoteText.Text = "Применяется сразу после сохранения";
        }

        PreviewKeyDown += OnWindowPreviewKeyDown;
        RefreshVisualState();
    }

    private void RefreshVisualState()
    {
        var isEncoder = _selectedMode == InputControlMode.Encoder;

        EncoderCard.Background = isEncoder ? CardSelectedBrush : CardNormalBrush;
        EncoderCard.BorderBrush = isEncoder ? AccentBrush : HairlineBrush;
        EncoderDot.Visibility = isEncoder ? Visibility.Visible : Visibility.Collapsed;

        KeyboardCard.Background = !isEncoder ? CardSelectedBrush : CardNormalBrush;
        KeyboardCard.BorderBrush = !isEncoder ? AccentBrush : HairlineBrush;
        KeyboardDot.Visibility = !isEncoder ? Visibility.Visible : Visibility.Collapsed;

        BindingsPanel.Visibility = isEncoder ? Visibility.Collapsed : Visibility.Visible;

        UpdateKeycapButton(OpenHotkeyBtn, RecordingSlot.OpenHotkey,
            VkKeyFormatter.FormatHotkey(_bindings.OpenModifiers, _bindings.OpenKeyVk));
        UpdateKeycapButton(LeftKeyBtn, RecordingSlot.RotateLeft,
            VkKeyFormatter.FormatKey(_bindings.RotateLeftVk));
        UpdateKeycapButton(RightKeyBtn, RecordingSlot.RotateRight,
            VkKeyFormatter.FormatKey(_bindings.RotateRightVk));
        UpdateKeycapButton(ConfirmKeyBtn, RecordingSlot.Confirm,
            VkKeyFormatter.FormatKey(_bindings.ConfirmVk));

        HintText.Text = _recordingSlot switch
        {
            RecordingSlot.OpenHotkey => "Нажмите комбинацию (например Alt + ~ или Ctrl + Alt + Space). Esc — отмена.",
            RecordingSlot.None => "Кликните на клавишу, чтобы переназначить. Esc — выход из колеса.",
            _ => "Нажмите нужную клавишу. Esc — отмена."
        };
    }

    private void UpdateKeycapButton(System.Windows.Controls.Button btn, RecordingSlot slot, string label)
    {
        var isRecording = _recordingSlot == slot;
        btn.Content = isRecording ? "Нажмите…" : label;
        btn.Background = isRecording ? KeycapRecordingBg : KeycapNormalBrush;
        btn.BorderBrush = isRecording ? AccentBrush : HairlineBrush;
    }

    private void EncoderCard_Click(object sender, MouseButtonEventArgs e)
    {
        _recordingSlot = RecordingSlot.None;
        _selectedMode = InputControlMode.Encoder;
        RefreshVisualState();
    }

    private void KeyboardCard_Click(object sender, MouseButtonEventArgs e)
    {
        _recordingSlot = RecordingSlot.None;
        _selectedMode = InputControlMode.Keyboard;
        RefreshVisualState();
    }

    private void RecordOpenHotkey_Click(object sender, RoutedEventArgs e)
    {
        _recordingSlot = _recordingSlot == RecordingSlot.OpenHotkey ? RecordingSlot.None : RecordingSlot.OpenHotkey;
        RefreshVisualState();
    }

    private void RecordLeftKey_Click(object sender, RoutedEventArgs e)
    {
        _recordingSlot = _recordingSlot == RecordingSlot.RotateLeft ? RecordingSlot.None : RecordingSlot.RotateLeft;
        RefreshVisualState();
    }

    private void RecordRightKey_Click(object sender, RoutedEventArgs e)
    {
        _recordingSlot = _recordingSlot == RecordingSlot.RotateRight ? RecordingSlot.None : RecordingSlot.RotateRight;
        RefreshVisualState();
    }

    private void RecordConfirmKey_Click(object sender, RoutedEventArgs e)
    {
        _recordingSlot = _recordingSlot == RecordingSlot.Confirm ? RecordingSlot.None : RecordingSlot.Confirm;
        RefreshVisualState();
    }

    private void ResetBindingsBtn_Click(object sender, RoutedEventArgs e)
    {
        _recordingSlot = RecordingSlot.None;
        _bindings = new KeyboardControlBindings();
        RefreshVisualState();
    }

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var actualKey = e.Key == Key.System ? e.SystemKey : e.Key;

        if (_recordingSlot == RecordingSlot.None)
        {
            if (actualKey == Key.Escape && !_isFirstRun)
            {
                DialogResult = false;
                Close();
            }
            return;
        }

        e.Handled = true;

        if (actualKey == Key.Escape)
        {
            _recordingSlot = RecordingSlot.None;
            RefreshVisualState();
            return;
        }

        if (VkKeyFormatter.IsModifierKey(actualKey))
        {
            return;
        }

        var vk = VkKeyFormatter.ToVirtualKey(actualKey);
        if (vk <= 0 || VkKeyFormatter.IsModifierVk(vk))
        {
            return;
        }

        if (_recordingSlot == RecordingSlot.OpenHotkey)
        {
            var mods = VkKeyFormatter.FromWpfModifiers(Keyboard.Modifiers);
            var isFunctionKey = vk is >= 0x70 and <= 0x87;
            if (mods == KeyModifiers.None && !isFunctionKey)
            {
                HintText.Text = "Для открытия нужна комбинация с Alt / Ctrl / Shift или клавиша F1–F24.";
                return;
            }

            _bindings.OpenModifiers = mods;
            _bindings.OpenKeyVk = vk;
        }
        else if (_recordingSlot == RecordingSlot.RotateLeft)
        {
            _bindings.RotateLeftVk = vk;
        }
        else if (_recordingSlot == RecordingSlot.RotateRight)
        {
            _bindings.RotateRightVk = vk;
        }
        else if (_recordingSlot == RecordingSlot.Confirm)
        {
            _bindings.ConfirmVk = vk;
        }

        _recordingSlot = RecordingSlot.None;
        RefreshVisualState();
    }

    private void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
