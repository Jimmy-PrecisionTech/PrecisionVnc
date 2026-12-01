// PrecisionVnc - remote desktop viewer for Macs and VNC servers
// Copyright (c) 2026 Jimmy Björklund, Precision Tech (https://precisiontech.se/)
// SPDX-License-Identifier: MIT
// Licensed under the MIT License, see the LICENSE file. Provided "AS IS", without warranty of any kind; use at your own risk.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using System.Xml.Linq;

namespace PrecisionVnc
{
    class SavedConnection
    {
        public string Name = "";
        public string HostText = "";
        public string Username = "";
        public string Password;      // null = not remembered
        public bool ViewOnly;
        public bool Shared = true;
        public bool Scale = true;
        public bool LowColor;

        public override string ToString() { return Name; }
    }

    // Saved connections in %APPDATA%\PrecisionVnc\connections.xml.
    // Passwords are encrypted with Windows DPAPI (current user), so only this Windows account can read them.
    static class ConnectionStore
    {
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PrecisionVnc saved password v1");

        public static string SettingsDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrecisionVnc"); }
        }

        static string FilePath { get { return Path.Combine(SettingsDir, "connections.xml"); } }

        public static List<SavedConnection> Load()
        {
            var list = new List<SavedConnection>();
            try
            {
                if (!File.Exists(FilePath)) return list;
                XDocument doc = XDocument.Load(FilePath);
                foreach (XElement e in doc.Root.Elements("connection"))
                {
                    var c = new SavedConnection();
                    c.Name = (string)e.Attribute("name") ?? "";
                    c.HostText = (string)e.Attribute("host") ?? "";
                    c.Username = (string)e.Attribute("username") ?? "";
                    c.ViewOnly = (bool?)e.Attribute("viewOnly") ?? false;
                    c.Shared = (bool?)e.Attribute("shared") ?? true;
                    c.Scale = (bool?)e.Attribute("scale") ?? true;
                    c.LowColor = (bool?)e.Attribute("lowColor") ?? false;
                    string enc = (string)e.Element("password");
                    if (!string.IsNullOrEmpty(enc)) c.Password = Unprotect(enc);
                    if (c.Name.Length > 0 && c.HostText.Length > 0) list.Add(c);
                }
            }
            catch { }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        public static void Save(List<SavedConnection> list)
        {
            var root = new XElement("connections");
            foreach (SavedConnection c in list)
            {
                var e = new XElement("connection",
                    new XAttribute("name", c.Name),
                    new XAttribute("host", c.HostText),
                    new XAttribute("username", c.Username ?? ""),
                    new XAttribute("viewOnly", c.ViewOnly),
                    new XAttribute("shared", c.Shared),
                    new XAttribute("scale", c.Scale),
                    new XAttribute("lowColor", c.LowColor));
                if (!string.IsNullOrEmpty(c.Password)) e.Add(new XElement("password", Protect(c.Password)));
                root.Add(e);
            }
            Directory.CreateDirectory(SettingsDir);
            string tmp = FilePath + ".tmp";
            new XDocument(root).Save(tmp);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }

        // Adds or replaces (by name, case-insensitive).
        public static void AddOrReplace(SavedConnection c)
        {
            List<SavedConnection> list = Load();
            list.RemoveAll(x => string.Equals(x.Name, c.Name, StringComparison.CurrentCultureIgnoreCase));
            list.Add(c);
            Save(list);
        }

        public static void Delete(string name)
        {
            List<SavedConnection> list = Load();
            list.RemoveAll(x => string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase));
            Save(list);
        }

        public static SavedConnection Find(string name)
        {
            foreach (SavedConnection c in Load())
                if (string.Equals(c.Name, name, StringComparison.CurrentCultureIgnoreCase)) return c;
            return null;
        }

        static string Protect(string s)
        {
            byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(s), Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(data);
        }

        static string Unprotect(string b64)
        {
            try
            {
                byte[] data = ProtectedData.Unprotect(Convert.FromBase64String(b64), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data);
            }
            catch { return null; } // e.g. file copied from another user/PC
        }

        // Asks for a name (and whether to remember the password), then saves.
        // Returns the saved name, or null if cancelled.
        public static string PromptAndSave(IWin32Window owner, SavedConnection c)
        {
            using (var dlg = new SaveConnectionDialog(c.Name, !string.IsNullOrEmpty(c.Password)))
            {
                while (true)
                {
                    if (dlg.ShowDialog(owner) != DialogResult.OK) return null;
                    string name = dlg.ConnectionName;
                    if (Find(name) != null &&
                        MessageBox.Show(owner, "A saved connection named \"" + name + "\" already exists. Replace it?",
                            "PrecisionVnc", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                        continue;
                    c.Name = name;
                    if (!dlg.RememberPassword) c.Password = null;
                    try { AddOrReplace(c); }
                    catch (Exception ex)
                    {
                        MessageBox.Show(owner, "Could not save the connection.\n\n" + ex.Message, "PrecisionVnc",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return null;
                    }
                    return name;
                }
            }
        }
    }

    // Simple app-wide preferences in %APPDATA%\PrecisionVnc\settings.txt (key=value lines).
    static class AppSettings
    {
        static string FilePath { get { return Path.Combine(ConnectionStore.SettingsDir, "settings.txt"); } }

        static Dictionary<string, string> Read()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(FilePath))
                    foreach (string line in File.ReadAllLines(FilePath))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    }
            }
            catch { }
            return d;
        }

        public static int GetInt(string key, int defaultValue)
        {
            string v; int n;
            return Read().TryGetValue(key, out v) && int.TryParse(v, out n) ? n : defaultValue;
        }

        public static void Set(string key, string value)
        {
            try
            {
                var d = Read();
                d[key] = value;
                var lines = new List<string>();
                foreach (var kv in d) lines.Add(kv.Key + "=" + kv.Value);
                Directory.CreateDirectory(ConnectionStore.SettingsDir);
                File.WriteAllLines(FilePath, lines.ToArray());
            }
            catch { }
        }
    }
    class SaveConnectionDialog : Form
    {
        readonly TextBox nameBox = new TextBox();
        readonly CheckBox rememberBox = new CheckBox();

        public string ConnectionName { get { return nameBox.Text.Trim(); } }
        public bool RememberPassword { get { return rememberBox.Checked; } }

        public SaveConnectionDialog(string defaultName, bool hasPassword)
        {
            Text = "Save Connection";
            Icon = AppIcon.Get();
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            Font = SystemFonts.MessageBoxFont;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);

            var t = new TableLayoutPanel();
            t.ColumnCount = 2;
            t.AutoSize = true;
            t.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var label = new Label();
            label.Text = "&Name:";
            label.AutoSize = true;
            label.Anchor = AnchorStyles.Left;
            nameBox.Width = 240;
            nameBox.Text = defaultName;
            rememberBox.Text = "Remember password (encrypted for your Windows account)";
            rememberBox.AutoSize = true;
            rememberBox.Enabled = hasPassword;
            var buttons = new FlowLayoutPanel();
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.AutoSize = true;
            buttons.Dock = DockStyle.Fill;
            var ok = new Button();
            ok.Text = "Save";
            ok.AutoSize = true;
            var cancel = new Button();
            cancel.Text = "Cancel";
            cancel.AutoSize = true;
            cancel.DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);

            t.Controls.Add(label, 0, 0);
            t.Controls.Add(nameBox, 1, 0);
            t.Controls.Add(rememberBox, 1, 1);
            t.Controls.Add(buttons, 0, 2);
            t.SetColumnSpan(buttons, 2);
            Controls.Add(t);
            AcceptButton = ok;
            CancelButton = cancel;
            ok.Click += (s, e) =>
            {
                if (ConnectionName.Length == 0) { nameBox.Focus(); return; }
                DialogResult = DialogResult.OK;
            };
        }
    }
}
