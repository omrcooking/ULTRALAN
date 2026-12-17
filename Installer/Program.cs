using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ULTRALAN_Installer
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new InstallerForm());
        }
    }

    public class InstallerForm : Form
    {
        private readonly TextBox _pathBox;
        private readonly Label _statusLabel;
        private readonly Button _installBtn;
        private readonly Button _uninstallBtn;
        private readonly Label _logLabel;

        public InstallerForm()
        {
            Text = "ULTRALAN Mod Installer v1.0";
            Size = new Size(560, 390);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(14, 14, 18);
            ForeColor = Color.White;

            var title = new Label
            {
                Text = "ULTRALAN // P2P LAN MULTIPLAYER",
                Font = new Font("Consolas", 15f, FontStyle.Bold),
                ForeColor = Color.FromArgb(255, 60, 60),
                Location = new Point(22, 18),
                Size = new Size(500, 30)
            };
            Controls.Add(title);

            var sub = new Label
            {
                Text = "Installs BepInEx 5.4.23.2 (x64) + ULTRALAN.dll into your ULTRAKILL folder.",
                Font = new Font("Segoe UI", 9.5f),
                ForeColor = Color.FromArgb(200, 200, 210),
                Location = new Point(22, 50),
                Size = new Size(500, 22)
            };
            Controls.Add(sub);

            var pathLbl = new Label
            {
                Text = "ULTRAKILL Folder:",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Location = new Point(22, 86),
                Size = new Size(200, 20)
            };
            Controls.Add(pathLbl);

            _pathBox = new TextBox
            {
                Location = new Point(22, 110),
                Size = new Size(415, 26),
                BackColor = Color.FromArgb(28, 28, 34),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 9.5f)
            };
            _pathBox.TextChanged += (_, _) => RefreshStatus();
            Controls.Add(_pathBox);

            var browseBtn = new Button
            {
                Text = "Browse...",
                Location = new Point(445, 109),
                Size = new Size(80, 27),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(42, 42, 50),
                ForeColor = Color.White
            };
            browseBtn.Click += (_, _) => BrowseFolder();
            Controls.Add(browseBtn);

            _statusLabel = new Label
            {
                Location = new Point(22, 146),
                Size = new Size(503, 44),
                Font = new Font("Consolas", 9f),
                ForeColor = Color.FromArgb(255, 215, 80)
            };
            Controls.Add(_statusLabel);

            _installBtn = new Button
            {
                Text = "INSTALL / UPDATE ULTRALAN",
                Location = new Point(22, 202),
                Size = new Size(320, 44),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(185, 25, 25),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold)
            };
            _installBtn.FlatAppearance.BorderSize = 0;
            _installBtn.Click += (_, _) => InstallMod();
            Controls.Add(_installBtn);

            _uninstallBtn = new Button
            {
                Text = "UNINSTALL",
                Location = new Point(352, 202),
                Size = new Size(173, 44),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(45, 45, 55),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold)
            };
            _uninstallBtn.FlatAppearance.BorderColor = Color.FromArgb(90, 90, 105);
            _uninstallBtn.Click += (_, _) => UninstallMod();
            Controls.Add(_uninstallBtn);

            _logLabel = new Label
            {
                Location = new Point(22, 256),
                Size = new Size(503, 36),
                Font = new Font("Segoe UI", 9f),
                ForeColor = Color.LightGreen,
                Text = ""
            };
            Controls.Add(_logLabel);

            var mochiPanel = new Panel
            {
                Location = new Point(22, 298),
                Size = new Size(503, 44),
                BackColor = Color.FromArgb(24, 24, 30)
            };
            var mochiLbl = new Label
            {
                Text = "Need P2P over Internet without port forwarding? Use Mochi!",
                Location = new Point(10, 13),
                Size = new Size(340, 20),
                Font = new Font("Segoe UI", 8.8f),
                ForeColor = Color.FromArgb(210, 210, 220)
            };
            var mochiBtn = new Button
            {
                Text = "GET MOCHI",
                Location = new Point(365, 8),
                Size = new Size(128, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(65, 65, 80),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
            };
            mochiBtn.Click += (_, _) => Process.Start(new ProcessStartInfo("https://omrcooking.github.io/mochi/") { UseShellExecute = true });
            mochiPanel.Controls.Add(mochiLbl);
            mochiPanel.Controls.Add(mochiBtn);
            Controls.Add(mochiPanel);

            _pathBox.Text = DetectUltrakillPath() ?? @"C:\Program Files (x86)\Steam\steamapps\common\ULTRAKILL";
            RefreshStatus();
        }

        private void BrowseFolder()
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "Select your ULTRAKILL installation folder (contains ULTRAKILL.exe)"
            };
            if (dlg.ShowDialog() == DialogResult.OK)
                _pathBox.Text = dlg.SelectedPath;
        }

        private void RefreshStatus()
        {
            string dir = _pathBox.Text.Trim();
            bool hasExe = File.Exists(Path.Combine(dir, "ULTRAKILL.exe"));
            bool hasBep = File.Exists(Path.Combine(dir, "winhttp.dll")) && Directory.Exists(Path.Combine(dir, "BepInEx", "core"));
            bool hasMod = File.Exists(Path.Combine(dir, "BepInEx", "plugins", "ULTRALAN", "ULTRALAN.dll"));

            if (!hasExe)
            {
                _statusLabel.ForeColor = Color.FromArgb(255, 110, 110);
                _statusLabel.Text = "ULTRAKILL.exe not found in this folder.\nPlease click Browse... and select your ULTRAKILL folder.";
                _installBtn.Enabled = false;
                _uninstallBtn.Enabled = false;
                return;
            }

            _installBtn.Enabled = true;
            _uninstallBtn.Enabled = hasMod;
            _statusLabel.ForeColor = Color.FromArgb(255, 215, 80);
            _statusLabel.Text =
                $"ULTRAKILL.exe: FOUND\n" +
                $"BepInEx 5: {(hasBep ? "INSTALLED" : "WILL BE INSTALLED")}   |   " +
                $"ULTRALAN Mod: {(hasMod ? "INSTALLED" : "NOT INSTALLED")}";
        }

        private void InstallMod()
        {
            try
            {
                string dir = _pathBox.Text.Trim();
                if (!File.Exists(Path.Combine(dir, "ULTRAKILL.exe")))
                {
                    MessageBox.Show("ULTRAKILL.exe not found in the selected folder.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                var asm = Assembly.GetExecutingAssembly();

                // 1. Extract BepInEx if not already present
                if (!File.Exists(Path.Combine(dir, "winhttp.dll")) || !Directory.Exists(Path.Combine(dir, "BepInEx", "core")))
                {
                    using var bepStream = asm.GetManifestResourceStream("ULTRALAN_Installer.Assets.BepInEx.zip")
                        ?? throw new Exception("Embedded BepInEx.zip missing.");
                    using var archive = new ZipArchive(bepStream, ZipArchiveMode.Read);
                    archive.ExtractToDirectory(dir, overwriteFiles: true);
                }

                // 2. Write ULTRALAN.dll
                string pluginDir = Path.Combine(dir, "BepInEx", "plugins", "ULTRALAN");
                Directory.CreateDirectory(pluginDir);
                string targetDll = Path.Combine(pluginDir, "ULTRALAN.dll");

                using (var dllStream = asm.GetManifestResourceStream("ULTRALAN_Installer.Assets.ULTRALAN.dll")
                    ?? throw new Exception("Embedded ULTRALAN.dll missing."))
                using (var fs = File.Create(targetDll))
                {
                    dllStream.CopyTo(fs);
                }

                _logLabel.ForeColor = Color.LightGreen;
                _logLabel.Text = "SUCCESS! ULTRALAN installed. Launch ULTRAKILL and click PLAY LAN!";
                RefreshStatus();
            }
            catch (Exception ex)
            {
                _logLabel.ForeColor = Color.FromArgb(255, 110, 110);
                _logLabel.Text = $"Install failed: {ex.Message}";
            }
        }

        private void UninstallMod()
        {
            try
            {
                string dir = _pathBox.Text.Trim();
                string pluginDir = Path.Combine(dir, "BepInEx", "plugins", "ULTRALAN");
                if (Directory.Exists(pluginDir))
                    Directory.Delete(pluginDir, recursive: true);

                _logLabel.ForeColor = Color.FromArgb(255, 215, 80);
                _logLabel.Text = "ULTRALAN mod removed.";
                RefreshStatus();
            }
            catch (Exception ex)
            {
                _logLabel.ForeColor = Color.FromArgb(255, 110, 110);
                _logLabel.Text = $"Uninstall failed: {ex.Message}";
            }
        }

        private static string? DetectUltrakillPath()
        {
            var candidates = new List<string>
            {
                @"C:\Program Files (x86)\Steam\steamapps\common\ULTRAKILL",
                @"C:\Program Files\Steam\steamapps\common\ULTRAKILL",
                @"D:\SteamLibrary\steamapps\common\ULTRAKILL",
                @"E:\SteamLibrary\steamapps\common\ULTRAKILL"
            };

            try
            {
                string? steamPath = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                    ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;

                if (!string.IsNullOrEmpty(steamPath))
                {
                    candidates.Insert(0, Path.Combine(steamPath, "steamapps", "common", "ULTRAKILL"));
                    string vdf = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
                    if (File.Exists(vdf))
                    {
                        foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        {
                            string lib = m.Groups[1].Value.Replace("\\\\", "\\");
                            candidates.Insert(0, Path.Combine(lib, "steamapps", "common", "ULTRAKILL"));
                        }
                    }
                }
            }
            catch { }

            foreach (var c in candidates)
            {
                if (File.Exists(Path.Combine(c, "ULTRAKILL.exe")))
                    return c;
            }
            return null;
        }
    }
}