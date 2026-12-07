using AntigravityAccountManager.App.ViewModels;

namespace AntigravityAccountManager.App.Localization;

/// <summary>
/// Zero-dependency, instant live English / Vietnamese UI localization.
/// Raising PropertyChanged(string.Empty) refreshes every bound control in one pass with no restart.
/// </summary>
public sealed class AppStrings : ObservableObject
{
    private bool _isVietnamese;

    public bool IsVietnamese
    {
        get => _isVietnamese;
        private set
        {
            if (_isVietnamese == value) return;
            _isVietnamese = value;
            OnPropertyChanged(string.Empty);
        }
    }

    public string LanguageCode => IsVietnamese ? "vi" : "en";
    public string LanguageToggleLabel => IsVietnamese ? "VI ⇄ EN" : "EN ⇄ VI";

    public void SetLanguage(string? code)
    {
        IsVietnamese = string.Equals(code?.Trim(), "vi", StringComparison.OrdinalIgnoreCase);
    }

    public void Toggle() => IsVietnamese = !IsVietnamese;

    private string T(string en, string vi) => IsVietnamese ? vi : en;

    // Header & Footer
    public string AppTitle => "Antigravity Account Manager";
    public string AppSubtitle => T("Local DPAPI-Protected Profile Switcher", "Chuyển tài khoản local • Mã hóa Windows DPAPI");
    public string ClientLabel => T("Client:", "Ứng dụng:");
    public string PreflightButton => T("Preflight", "Kiểm tra");
    public string TrayHint => T(
        "Close/Minimize hides to System Tray (right-click icon to quick-switch)",
        "Đóng/Thu nhỏ sẽ ẩn xuống System Tray (chuột phải icon để đổi nhanh)");

    // Navigation Tabs
    public string TabSwitch => T("Switch", "Chuyển acc");
    public string TabAccounts => T("Accounts", "Tài khoản");
    public string TabBackups => T("Backups", "Sao lưu");
    public string TabActivity => T("Activity", "Lịch sử");
    public string TabSettings => T("Settings", "Cài đặt");

    // Switch Tab
    public string PreflightStatusTitle => T("Preflight Status", "Trạng thái kiểm tra");
    public string RecheckButton => T("Re-check", "Kiểm tra lại");
    public string SwitchActiveAccountTitle => T("Switch Active Account", "Chuyển tài khoản đang dùng");
    public string SwitchAccountButton => T("Switch Account", "Chuyển tài khoản");
    public string SwitchToNextButton => T("Switch to Next Account", "Sang acc kế tiếp");
    public string CancelButton => T("Cancel", "Hủy");
    public string ManualRecoveryTitle => T(
        "Manual Recovery Steps (shown only if rollback cannot be verified)",
        "Hướng dẫn khôi phục thủ công (chỉ hiện nếu rollback không thể xác minh)");

    // Accounts Tab
    public string ColOrder => "#";
    public string ColLabel => T("Label", "Tên gợi nhớ");
    public string ColExpectedAccount => T("Expected Account", "Email Google");
    public string ColActive => T("Active", "Đang dùng");
    public string ColNote => T("Note", "Ghi chú");
    public string CaptureTitle => T(
        "Capture Currently Signed-In Profile (Close Antigravity First)",
        "Lưu phiên đang đăng nhập (Đóng Antigravity trước)");
    public string LabelField => T("Label:", "Tên:");
    public string GoogleEmailField => T("Google Email:", "Email Google:");
    public string CaptureButton => T("Capture Active Profile", "Lưu profile hiện tại");
    public string MoveUpButton => T("▲ Up", "▲ Lên");
    public string MoveDownButton => T("▼ Down", "▼ Xuống");
    public string RenameButton => T("Rename", "Đổi tên");
    public string NoteField => T("Note:", "Ghi chú:");
    public string SaveNoteButton => T("Save Note", "Lưu ghi chú");
    public string RemoveButton => T("Remove", "Xóa");

    // Backups Tab
    public string ColBackupId => T("Backup ID", "Mã sao lưu");
    public string ColClient => T("Client", "Ứng dụng");
    public string ColVer => T("Ver", "Bản");
    public string ColStatus => T("Status", "Trạng thái");
    public string ColLkg => T("Last Known-Good", "Bản ổn định cuối");
    public string ColCreated => T("Created (UTC)", "Ngày tạo (UTC)");
    public string VerifyBackupButton => T("Verify SHA-256 Integrity", "Kiểm tra SHA-256");
    public string RestoreBackupButton => T("Restore Selected Backup", "Khôi phục bản đã chọn");

    // Activity Tab
    public string ColStarted => T("Started (UTC)", "Bắt đầu (UTC)");
    public string ColTarget => T("Target", "Mục tiêu");
    public string ColOutcome => T("Outcome", "Kết quả");
    public string ColCategory => T("Category", "Phân loại");
    public string ColSummary => T("Redacted Summary", "Tóm tắt (đã lọc bí mật)");

    // Settings Tab
    public string DetectedInstallTitle => T("Detected Installation", "Phát hiện cài đặt");
    public string VersionField => T("Version:", "Phiên bản:");
    public string ExecutableField => T("Executable:", "Đường dẫn:");
    public string LocalStorageTitle => T("Local Storage & Retention", "Lưu trữ local & Dọn dẹp");
    public string BackupDirField => T("Backup Directory:", "Thư mục Backup:");
    public string LogsDirField => T("Diagnostics Logs:", "Thư mục Logs:");
    public string MaxBackupsField => T("Max Backups Kept:", "Số backup giữ lại:");
    public string OpenButton => T("Open", "Mở");
    public string SaveSettingsButton => T("Save Settings", "Lưu cài đặt");
    public string ApplyRetentionButton => T("Apply Retention Now", "Dọn backup cũ ngay");

    // Tray Menu
    public string TrayOpen => T("Open Antigravity Account Manager", "Mở Antigravity Account Manager");
    public string TrayQuickSwitch => T("Quick Switch", "Chuyển nhanh");
    public string TraySwitchNext => T("Switch to Next Account", "Sang tài khoản kế tiếp");
    public string TrayNoAccounts => T("  (No saved accounts yet)", "  (Chưa có tài khoản nào)");
    public string TrayPreflight => T("Run Preflight", "Kiểm tra Preflight");
    public string TrayExit => T("Exit", "Thoát hoàn toàn");
}
