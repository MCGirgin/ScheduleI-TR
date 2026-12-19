using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScheduleITRInstaller;

public class MainForm : Form
{
    private readonly TextBox _txtPath;
    private readonly Button _btnBrowse;
    private readonly CheckBox _chkBackup;
    private readonly CheckBox _chkReinstallML;
    private readonly CheckBox _chkRemoveML;
    private readonly Button _btnInstall;
    private readonly Button _btnUninstall;
    private readonly ProgressBar _progress;
    private readonly TextBox _txtLog;

    public MainForm()
    {
        Text = "Schedule I (v0.4.8f10 beta) - Türkçe Yama Kurulumu";
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        ClientSize = new Size(580, 420);
        MinimumSize = new Size(540, 390);
        Font = new Font("Segoe UI", 9.5f);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14),
            ColumnCount = 1,
            RowCount = 9
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        for (int i = 0; i < 8; i++)
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var lblTitle = new Label
        {
            Text = "Schedule I - Türkçe Yama & MelonLoader Kurucu",
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2)
        };

        var lblSub = new Label
        {
            Text = "Steam -> Schedule I -> Özellikler -> Betalar -> v0.4.8 beta seçili olmalıdır.",
            ForeColor = Color.FromArgb(145, 70, 0),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10)
        };

        var pathPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8)
        };
        pathPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        pathPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _txtPath = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 3, 6, 0) };
        _btnBrowse = new Button { Text = "Gözat...", AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
        _btnBrowse.Click += (_, _) => BrowseGameDir();
        pathPanel.Controls.Add(_txtPath, 0, 0);
        pathPanel.Controls.Add(_btnBrowse, 1, 0);

        _chkBackup = new CheckBox
        {
            Text = "Kurulumdan önce kayıtlarımı Masaüstü'ne yedekle",
            Checked = true,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 2)
        };

        _chkReinstallML = new CheckBox
        {
            Text = "MelonLoader zaten kuruluysa üzerine yeniden kur",
            Checked = false,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 2)
        };

        _chkRemoveML = new CheckBox
        {
            Text = "Kaldırırken MelonLoader'ı da tamamen kaldır",
            Checked = false,
            AutoSize = true,
            Margin = new Padding(0, 2, 0, 10)
        };

        var btnRow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 0, 0, 8)
        };

        _btnInstall = new Button
        {
            Text = "Kur",
            Width = 150,
            Height = 36,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Margin = new Padding(0, 0, 10, 0)
        };
        _btnInstall.Click += async (_, _) => await InstallAsync();

        _btnUninstall = new Button
        {
            Text = "Kaldır",
            Width = 120,
            Height = 36
        };
        _btnUninstall.Click += async (_, _) => await UninstallAsync();

        btnRow.Controls.Add(_btnInstall);
        btnRow.Controls.Add(_btnUninstall);

        _progress = new ProgressBar
        {
            Dock = DockStyle.Fill,
            Height = 14,
            Margin = new Padding(0, 0, 0, 8)
        };

        _txtLog = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            BackColor = SystemColors.Window
        };

        root.Controls.Add(lblTitle, 0, 0);
        root.Controls.Add(lblSub, 0, 1);
        root.Controls.Add(pathPanel, 0, 2);
        root.Controls.Add(_chkBackup, 0, 3);
        root.Controls.Add(_chkReinstallML, 0, 4);
        root.Controls.Add(_chkRemoveML, 0, 5);
        root.Controls.Add(btnRow, 0, 6);
        root.Controls.Add(_progress, 0, 7);
        root.Controls.Add(_txtLog, 0, 8);

        Controls.Add(root);

        string? detected = FindScheduleIDir();
        if (detected is not null)
        {
            _txtPath.Text = detected;
            Log($"Oyun klasörü otomatik bulundu: {detected}");
        }
        else
        {
            Log("Oyun klasörü otomatik bulunamadı. 'Gözat...' ile Schedule I klasörünü seçin.");
        }
    }

    private void BrowseGameDir()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Schedule I.exe dosyasının bulunduğu klasörü seçin",
            UseDescriptionForTitle = true
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _txtPath.Text = dlg.SelectedPath;
            Log($"Seçilen klasör: {dlg.SelectedPath}");
        }
    }

    private bool ValidateGameDir(out string gameDir)
    {
        gameDir = _txtPath.Text.Trim();
        if (string.IsNullOrEmpty(gameDir) || !File.Exists(Path.Combine(gameDir, "Schedule I.exe")))
        {
            MessageBox.Show(
                this,
                "Seçilen klasörde 'Schedule I.exe' bulunamadı.\nLütfen doğru oyun klasörünü seçin.",
                "Geçersiz Klasör",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return false;
        }

        if (IsGameRunning())
        {
            MessageBox.Show(
                this,
                "Schedule I şu anda açık.\nLütfen oyunu tamamen kapatıp tekrar deneyin.",
                "Oyun Açık",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return false;
        }

        return true;
    }

    private async Task InstallAsync()
    {
        if (!ValidateGameDir(out string gameDir)) return;

        bool doBackup = _chkBackup.Checked;
        bool reinstallML = _chkReinstallML.Checked;
        SetBusy(true);

        try
        {
            bool missingDotNet = false;
            bool rebootRequired = false;
            await Task.Run(() =>
            {
                if (doBackup)
                {
                    string? backupPath = BackupSaves();
                    Log(backupPath is not null
                        ? $"Kayıtlar yedeklendi: {backupPath}"
                        : "Kayıt klasörü henüz yok, yedek atlandı.");
                }

                bool mlExists = CheckMelonLoaderInstalled(gameDir);
                if (!mlExists || reinstallML)
                {
                    Log("MelonLoader dosyaları kuruluyor...");
                    ExtractMelonLoader(gameDir);
                    Log("MelonLoader kuruldu.");
                }
                else
                {
                    Log("MelonLoader zaten kurulu, atlandı.");
                }

                Log("ScheduleITR.dll, tr_strings.json, tr_fallback.json ve tr_fallback_patterns.json kopyalanıyor...");
                ExtractResourceToFile("ScheduleITR.dll", Path.Combine(gameDir, "Mods", "ScheduleITR.dll"));
                ExtractResourceToFile("tr_strings.json", Path.Combine(gameDir, "UserData", "ScheduleITR", "tr_strings.json"));
                ExtractResourceToFile("tr_fallback.json", Path.Combine(gameDir, "UserData", "ScheduleITR", "tr_fallback.json"));
                ExtractResourceToFile("tr_fallback_patterns.json", Path.Combine(gameDir, "UserData", "ScheduleITR", "tr_fallback_patterns.json"));
                Log("Türkçe yama dosyaları kuruldu.");

                if (NeedsDotNetRuntime(gameDir))
                {
                    Log(".NET runtime bulunamadı, gömülü kurucu başlatılıyor (yönetici izni isteyebilir)...");
                    var (ok, reboot, rtMsg) = InstallEmbeddedRuntime();
                    Log(rtMsg);
                    missingDotNet = !ok;
                    rebootRequired = reboot;
                }
                else
                {
                    Log(".NET çalışma zamanı zaten kurulu, atlandı.");
                }
            });

            string msg =
                "Kurulum tamamlandı!\n\n" +
                "1. Steam'de v0.4.8 beta dalında olduğunuzdan emin olun.\n" +
                "2. İlk açılışta siyah MelonLoader konsolu 1-2 dakika sürebilir; kapatmayın.\n" +
                "3. Oyunda Settings -> Language -> Türkçe seçin.";

            if (rebootRequired)
                msg += "\n\nNot: .NET çalışma zamanı kuruldu; sorunsuz çalışması için bilgisayarı yeniden başlatmanız önerilir.";

            if (missingDotNet)
                msg += "\n\nNot: .NET 6.0 (veya üzeri) çalışma zamanı (x64) eksik görünüyor. Oyun açılmazsa MelonLoader'ın göstereceği bağlantıdan veya Microsoft'un resmi sayfasından .NET 6.0 Desktop Runtime (x64) kurabilirsiniz.";

            MessageBox.Show(this, msg, "Tamamlandı", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            Log($"HATA: {ex.Message}");
            MessageBox.Show(this, $"Kurulum sırasında hata oluştu:\n{ex.Message}", "Hata", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task UninstallAsync()
    {
        if (!ValidateGameDir(out string gameDir)) return;

        bool removeML = _chkRemoveML.Checked;
        string prompt = removeML
            ? "Türkçe yama VE MelonLoader dosyaları kaldırılacak.\nKayıtlarınıza dokunulmaz. Devam edilsin mi?"
            : "Yalnızca Türkçe yama dosyaları (ScheduleITR.dll, tr_strings.json, tr_fallback.json ve tr_fallback_patterns.json) kaldırılacak.\nKayıtlarınıza ve MelonLoader'a dokunulmaz. Devam edilsin mi?";

        if (MessageBox.Show(this, prompt, "Kaldırma Onayı", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        SetBusy(true);
        try
        {
            await Task.Run(() =>
            {
                string dllPath = Path.Combine(gameDir, "Mods", "ScheduleITR.dll");
                if (File.Exists(dllPath))
                {
                    File.Delete(dllPath);
                    Log("Silindi: Mods\\ScheduleITR.dll");
                }

                string dataDir = Path.Combine(gameDir, "UserData", "ScheduleITR");
                if (Directory.Exists(dataDir))
                {
                    Directory.Delete(dataDir, recursive: true);
                    Log("Silindi: UserData\\ScheduleITR");
                }

                if (removeML)
                {
                    RemoveMelonLoader(gameDir);
                    Log("MelonLoader dosyaları kaldırıldı.");
                }

                RemoveIfEmpty(Path.Combine(gameDir, "Mods"));
                RemoveIfEmpty(Path.Combine(gameDir, "Plugins"));
                RemoveIfEmpty(Path.Combine(gameDir, "UserData"));
            });

            Log("Kaldırma işlemi tamamlandı.");
            MessageBox.Show(this, "Kaldırma tamamlandı.", "Bilgi", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            Log($"HATA: {ex.Message}");
            MessageBox.Show(this, $"Kaldırma sırasında hata oluştu:\n{ex.Message}", "Hata", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _btnInstall.Enabled = !busy;
        _btnUninstall.Enabled = !busy;
        _btnBrowse.Enabled = !busy;
        _txtPath.Enabled = !busy;
        _chkBackup.Enabled = !busy;
        _chkReinstallML.Enabled = !busy;
        _chkRemoveML.Enabled = !busy;
        _progress.Style = busy ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
        if (!busy) _progress.Value = 0;
    }

    private void Log(string msg)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => Log(msg));
            return;
        }
        _txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}{Environment.NewLine}");
    }

    private static Stream GetResource(string resourceName)
    {
        return Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
               ?? throw new InvalidOperationException($"Gömülü kaynak bulunamadı: {resourceName}");
    }

    private static void ExtractResourceToFile(string resourceName, string destPath)
    {
        using Stream stream = GetResource(resourceName);
        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        using FileStream fs = File.Create(destPath);
        stream.CopyTo(fs);
    }

    private static bool CheckMelonLoaderInstalled(string gameDir)
    {
        if (!Directory.Exists(Path.Combine(gameDir, "MelonLoader")))
            return false;

        using Stream s = GetResource("MelonLoader.x64.zip");
        using var archive = new ZipArchive(s, ZipArchiveMode.Read);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            if (!entry.FullName.Contains('/') && !entry.FullName.Contains('\\'))
            {
                if (!File.Exists(Path.Combine(gameDir, entry.Name)))
                    return false;
            }
        }
        return true;
    }

    private static void ExtractMelonLoader(string gameDir)
    {
        string fullRoot = Path.GetFullPath(gameDir);
        if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
            fullRoot += Path.DirectorySeparatorChar;

        using Stream s = GetResource("MelonLoader.x64.zip");
        using var archive = new ZipArchive(s, ZipArchiveMode.Read);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            string relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            string dest = Path.GetFullPath(Path.Combine(fullRoot, relative));
            if (!dest.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Geçersiz arşiv yolu: {entry.FullName}");
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, overwrite: true);
        }
    }

    private static void RemoveMelonLoader(string gameDir)
    {
        string fullRoot = Path.GetFullPath(gameDir);
        if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
            fullRoot += Path.DirectorySeparatorChar;

        using Stream s = GetResource("MelonLoader.x64.zip");
        using var archive = new ZipArchive(s, ZipArchiveMode.Read);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            string relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            string dest = Path.GetFullPath(Path.Combine(fullRoot, relative));
            if (dest.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) && File.Exists(dest))
                File.Delete(dest);
        }

        string mlDir = Path.Combine(gameDir, "MelonLoader");
        if (Directory.Exists(mlDir))
            Directory.Delete(mlDir, recursive: true);
    }

    private static void RemoveIfEmpty(string dir)
    {
        if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            Directory.Delete(dir);
    }

    private static (bool Ok, bool RebootRequired, string Message) InstallEmbeddedRuntime()
    {
        string tempExe = Path.Combine(Path.GetTempPath(), $"ScheduleITR_dotnet_setup_{Guid.NewGuid():N}.exe");
        try
        {
            ExtractResourceToFile("dotnet-runtime-win-x64.exe", tempExe);
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = tempExe,
                Arguments = "/install /passive /norestart",
                UseShellExecute = true,
                Verb = "runas"
            });

            if (proc is null)
                return (false, false, "UYARI: .NET kurucu başlatılamadı.");

            proc.WaitForExit();
            return proc.ExitCode switch
            {
                0 or 1638 => (true, false, ".NET çalışma zamanı kuruldu."),
                3010 => (true, true, ".NET çalışma zamanı kuruldu (yeniden başlatma önerilir)."),
                1602 or 1223 => (false, false, "UYARI: .NET kurulumu kullanıcı tarafından iptal edildi."),
                _ => (false, false, $"UYARI: .NET kurucu beklenmeyen kodla kapandı: {proc.ExitCode}")
            };
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (false, false, "UYARI: .NET kurulumu için yönetici izni reddedildi.");
        }
        catch (Exception ex)
        {
            return (false, false, $"UYARI: .NET kurulumu başarısız oldu: {ex.Message}");
        }
        finally
        {
            try
            {
                if (File.Exists(tempExe))
                    File.Delete(tempExe);
            }
            catch { }
        }
    }

    private static bool NeedsDotNetRuntime(string gameDir)
    {
        if (!Directory.Exists(Path.Combine(gameDir, "MelonLoader", "net6")))
            return false;

        var candidates = new List<string>();
        string? dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(dotnetRoot))
            candidates.Add(dotnetRoot);
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet"));

        foreach (string root in candidates)
        {
            string shared = Path.Combine(root, "shared", "Microsoft.NETCore.App");
            if (!Directory.Exists(shared)) continue;

            foreach (string dir in Directory.GetDirectories(shared))
            {
                string ver = Path.GetFileName(dir);
                if (int.TryParse(ver.Split('.')[0], out int major) && major >= 6)
                    return false;
            }
        }
        return true;
    }

    private static string? BackupSaves()
    {
        string src = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "AppData", "LocalLow", "TVGS", "Schedule I");
        if (!Directory.Exists(src))
            return null;

        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string dst = Path.Combine(desktop, $"ScheduleI_Save_Yedek_{DateTime.Now:yyyyMMdd_HHmmss}");
        CopyDirectory(src, dst);
        return dst;
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.GetFiles(sourceDir))
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        foreach (string subDir in Directory.GetDirectories(sourceDir))
            CopyDirectory(subDir, Path.Combine(destDir, Path.GetFileName(subDir)));
    }

    private static bool IsGameRunning()
    {
        var procs = Process.GetProcessesByName("Schedule I");
        bool running = procs.Length > 0;
        foreach (var p in procs) p.Dispose();
        return running;
    }

    private static string? FindScheduleIDir()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddRoot(string? p)
        {
            if (!string.IsNullOrWhiteSpace(p))
                roots.Add(p.Replace('/', '\\').TrimEnd('\\'));
        }

        try
        {
            AddRoot(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string);
            AddRoot(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string);
            AddRoot(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath", null) as string);
        }
        catch { }

        var libraries = new HashSet<string>(roots, StringComparer.OrdinalIgnoreCase);
        foreach (string root in roots)
        {
            try
            {
                string vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                if (!File.Exists(vdf)) continue;
                string text = File.ReadAllText(vdf);
                foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
                {
                    string lib = m.Groups[1].Value.Replace("\\\\", "\\").TrimEnd('\\');
                    if (!string.IsNullOrWhiteSpace(lib))
                        libraries.Add(lib);
                }
            }
            catch { }
        }

        foreach (string lib in libraries)
        {
            string candidate = Path.Combine(lib, "steamapps", "common", "Schedule I");
            if (File.Exists(Path.Combine(candidate, "Schedule I.exe")))
                return candidate;
        }

        return null;
    }
}

