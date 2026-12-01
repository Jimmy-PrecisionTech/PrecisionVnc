// PrecisionVnc - remote desktop viewer for Macs and VNC servers
// Copyright (c) 2026 Jimmy Björklund, Precision Tech (https://precisiontech.se/)
// SPDX-License-Identifier: MIT
// Licensed under the MIT License, see the LICENSE file. Provided "AS IS", without warranty of any kind; use at your own risk.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace PrecisionVnc
{
    class ConnectOptions
    {
        public string HostText;
        public string Host;
        public int Port;
        public string Username;
        public string Password;
        public bool ViewOnly;
        public bool Shared;
        public bool Scale;
        public bool LowColor;

        // Accepts "host", "host:display" (display < 100 => 5900+display), "host:port", "host::port", "[ipv6]:port".
        public static void ParseHost(string text, out string host, out int port)
        {
            string s = text.Trim();
            string rest = "";
            port = 5900;
            if (s.StartsWith("["))
            {
                int end = s.IndexOf(']');
                if (end < 0) throw new FormatException("Missing ']' in address.");
                host = s.Substring(1, end - 1);
                rest = s.Substring(end + 1);
            }
            else
            {
                int first = s.IndexOf(':'), last = s.LastIndexOf(':');
                int dbl = s.IndexOf("::", StringComparison.Ordinal);
                if (first < 0) host = s;
                else if (first == last) { host = s.Substring(0, first); rest = s.Substring(first); }
                else if (dbl == first && last == first + 1) { host = s.Substring(0, first); rest = s.Substring(first); }
                else host = s; // bare IPv6 address
            }
            if (host.Length == 0) throw new FormatException("Enter a host name or IP address.");
            if (Uri.CheckHostName(host) == UriHostNameType.Unknown)
                throw new FormatException("\"" + host + "\" is not a valid host name or IP address.");
            if (rest.Length == 0) return;
            int n;
            if (rest.StartsWith("::"))
            {
                if (!int.TryParse(rest.Substring(2), out n) || n <= 0 || n > 65535) throw new FormatException("Invalid port number.");
                port = n;
            }
            else if (rest.StartsWith(":"))
            {
                if (!int.TryParse(rest.Substring(1), out n) || n < 0 || n > 65535) throw new FormatException("Invalid display or port number.");
                port = n < 100 ? 5900 + n : n;
            }
            else throw new FormatException("Invalid address.");
        }
    }

    class ConnectDialog : Form
    {
        readonly ComboBox hostBox = new ComboBox();
        readonly TextBox userBox = new TextBox();
        readonly TextBox passwordBox = new TextBox();
        readonly CheckBox viewOnlyBox = new CheckBox();
        readonly CheckBox sharedBox = new CheckBox();
        readonly CheckBox scaleBox = new CheckBox();
        readonly CheckBox lowColorBox = new CheckBox();
        readonly Button connectButton = new Button();
        readonly Button cancelButton = new Button();
        readonly Label statusLabel = new Label();
        readonly ListBox savedList = new ListBox();
        readonly Button saveButton = new Button();
        readonly Button deleteButton = new Button();
        bool connecting;

        public RfbClient Client { get; private set; }
        public ConnectOptions Options { get; private set; }

        static string SettingsDir { get { return ConnectionStore.SettingsDir; } }
        static string HistoryFile { get { return Path.Combine(SettingsDir, "history.txt"); } }
        static string UserFile { get { return Path.Combine(SettingsDir, "username.txt"); } }

        public ConnectDialog(string initialHost, ConnectOptions previous)
        {
            Text = "PrecisionVnc - Connect";
            Icon = AppIcon.Get();
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Font;
            Font = SystemFonts.MessageBoxFont;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);

            var table = new TableLayoutPanel();
            table.ColumnCount = 2;
            table.AutoSize = true;
            table.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            hostBox.Width = 260;
            // Select the whole address when entering the box, so typing replaces it instead of mixing with it.
            bool selectOnClick = false;
            hostBox.Enter += (s, e) => { selectOnClick = true; BeginInvoke(new Action(hostBox.SelectAll)); };
            hostBox.MouseUp += (s, e) => { if (selectOnClick) { selectOnClick = false; hostBox.SelectAll(); } };
            hostBox.Leave += (s, e) => selectOnClick = false;
            hostBox.DropDownStyle = ComboBoxStyle.DropDown;
            userBox.Width = 260;
            passwordBox.Width = 260;
            passwordBox.UseSystemPasswordChar = true;
            viewOnlyBox.Text = "View only (don't send mouse or keyboard input)";
            viewOnlyBox.AutoSize = true;
            sharedBox.Text = "Shared session (allow other viewers to stay connected)";
            sharedBox.AutoSize = true;
            sharedBox.Checked = true;
            scaleBox.Text = "Scale remote screen to fit the window";
            scaleBox.AutoSize = true;
            scaleBox.Checked = true;
            lowColorBox.Text = "Faster on slow networks (16-bit colour, less data)";
            lowColorBox.AutoSize = true;
            lowColorBox.Checked = false;
            statusLabel.AutoSize = true;
            statusLabel.MaximumSize = new Size(420, 0);
            statusLabel.ForeColor = Color.Firebrick;

            table.Controls.Add(MakeLabel("&Server:"), 0, 0);
            table.Controls.Add(hostBox, 1, 0);
            table.Controls.Add(MakeLabel("&Username:"), 0, 1);
            table.Controls.Add(userBox, 1, 1);
            table.Controls.Add(MakeLabel("&Password:"), 0, 2);
            table.Controls.Add(passwordBox, 1, 2);
            table.Controls.Add(viewOnlyBox, 1, 3);
            table.Controls.Add(sharedBox, 1, 4);
            table.Controls.Add(scaleBox, 1, 5);
            table.Controls.Add(lowColorBox, 1, 6);
            var hint = MakeLabel("Examples: 192.168.1.10   host:1   host::5901" + Environment.NewLine + "Username is needed for Macs (Screen Sharing); leave empty for other VNC servers.");
            hint.ForeColor = SystemColors.GrayText;
            table.Controls.Add(hint, 1, 7);
            table.Controls.Add(statusLabel, 0, 8);
            table.SetColumnSpan(statusLabel, 2);

            var buttons = new FlowLayoutPanel();
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.AutoSize = true;
            buttons.Dock = DockStyle.Fill;
            connectButton.Text = "Connect";
            connectButton.AutoSize = true;
            cancelButton.Text = "Cancel";
            cancelButton.AutoSize = true;
            buttons.Controls.Add(cancelButton);
            buttons.Controls.Add(connectButton);
            var about = new LinkLabel();
            about.Text = "About";
            about.AutoSize = true;
            about.Margin = new Padding(3, 8, 24, 3);
            about.LinkClicked += (s, e) => AboutDialog.ShowAbout(this);
            buttons.Controls.Add(about);
            table.Controls.Add(buttons, 0, 9);
            table.SetColumnSpan(buttons, 2);

            // Left: saved connections. Right: the connection form.
            var left = new TableLayoutPanel();
            left.ColumnCount = 1;
            left.RowCount = 3;
            left.Dock = DockStyle.Fill;
            left.Margin = new Padding(0, 0, 12, 0);
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.Controls.Add(MakeLabel("Sa&ved connections:"), 0, 0);
            savedList.Width = 190;
            savedList.Dock = DockStyle.Fill;
            savedList.IntegralHeight = false;
            left.Controls.Add(savedList, 0, 1);
            var listButtons = new FlowLayoutPanel();
            listButtons.AutoSize = true;
            listButtons.Margin = Padding.Empty;
            saveButton.Text = "&Save...";
            saveButton.AutoSize = true;
            deleteButton.Text = "&Delete";
            deleteButton.AutoSize = true;
            listButtons.Controls.Add(saveButton);
            listButtons.Controls.Add(deleteButton);
            left.Controls.Add(listButtons, 0, 2);

            var outer = new TableLayoutPanel();
            outer.ColumnCount = 2;
            outer.AutoSize = true;
            outer.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            outer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            outer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            outer.Controls.Add(left, 0, 0);
            outer.Controls.Add(table, 1, 0);

            Controls.Add(outer);
            AcceptButton = connectButton;
            CancelButton = cancelButton;
            connectButton.Click += (s, e) => BeginConnect();
            cancelButton.Click += (s, e) => Close();
            savedList.SelectedIndexChanged += (s, e) => { var c = savedList.SelectedItem as SavedConnection; if (c != null) Apply(c); UpdateListButtons(); };
            savedList.DoubleClick += (s, e) => { if (savedList.SelectedItem != null) BeginConnect(); };
            savedList.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) DeleteSelected(); };
            saveButton.Click += (s, e) => SaveCurrent();
            deleteButton.Click += (s, e) => DeleteSelected();

            foreach (string h in LoadHistory()) hostBox.Items.Add(h);
            if (hostBox.Items.Count > 0) hostBox.SelectedIndex = 0;
            try { if (File.Exists(UserFile)) userBox.Text = File.ReadAllText(UserFile).Trim(); } catch { }
            if (previous != null)
            {
                viewOnlyBox.Checked = previous.ViewOnly;
                sharedBox.Checked = previous.Shared;
                scaleBox.Checked = previous.Scale;
                lowColorBox.Checked = previous.LowColor;
            }
            RefreshSaved(null);
            // The command-line argument / previous session may be a saved connection name or an address.
            if (!string.IsNullOrEmpty(initialHost) && !SelectSaved(initialHost)) hostBox.Text = initialHost;
        }

        // ---------------------------------------------------------------- saved connections

        void RefreshSaved(string select)
        {
            savedList.BeginUpdate();
            savedList.Items.Clear();
            foreach (SavedConnection c in ConnectionStore.Load()) savedList.Items.Add(c);
            savedList.EndUpdate();
            if (select != null) SelectSaved(select);
            UpdateListButtons();
        }

        bool SelectSaved(string name)
        {
            for (int i = 0; i < savedList.Items.Count; i++)
                if (string.Equals(((SavedConnection)savedList.Items[i]).Name, name, StringComparison.CurrentCultureIgnoreCase))
                {
                    savedList.SelectedIndex = i;
                    return true;
                }
            return false;
        }

        void Apply(SavedConnection c)
        {
            // Clear/align the history selection first; otherwise the combo box re-applies the old
            // selected item when its window is created and overwrites the text.
            int idx = hostBox.FindStringExact(c.HostText);
            hostBox.SelectedIndex = idx;
            if (idx < 0) hostBox.Text = c.HostText;
            userBox.Text = c.Username;
            passwordBox.Text = c.Password ?? "";
            viewOnlyBox.Checked = c.ViewOnly;
            sharedBox.Checked = c.Shared;
            scaleBox.Checked = c.Scale;
            lowColorBox.Checked = c.LowColor;
            statusLabel.Text = "";
        }

        void UpdateListButtons()
        {
            deleteButton.Enabled = !connecting && savedList.SelectedItem != null;
            saveButton.Enabled = !connecting;
        }

        void SaveCurrent()
        {
            string hostText = hostBox.Text.Trim();
            try { string h; int p; ConnectOptions.ParseHost(hostText, out h, out p); }
            catch (FormatException ex) { statusLabel.ForeColor = Color.Firebrick; statusLabel.Text = ex.Message; return; }
            var selected = savedList.SelectedItem as SavedConnection;
            var c = new SavedConnection();
            c.Name = selected != null && selected.HostText == hostText ? selected.Name : hostText;
            c.HostText = hostText;
            c.Username = userBox.Text.Trim();
            c.Password = passwordBox.Text.Length > 0 ? passwordBox.Text : null;
            c.ViewOnly = viewOnlyBox.Checked;
            c.Shared = sharedBox.Checked;
            c.Scale = scaleBox.Checked;
            c.LowColor = lowColorBox.Checked;
            string name = ConnectionStore.PromptAndSave(this, c);
            if (name != null) RefreshSaved(name);
        }

        void DeleteSelected()
        {
            var c = savedList.SelectedItem as SavedConnection;
            if (c == null || connecting) return;
            if (MessageBox.Show(this, "Delete the saved connection \"" + c.Name + "\"?", "PrecisionVnc",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { ConnectionStore.Delete(c.Name); }
            catch (Exception ex) { MessageBox.Show(this, "Could not delete the connection.\n\n" + ex.Message, "PrecisionVnc"); }
            RefreshSaved(null);
        }

        static Label MakeLabel(string text)
        {
            var l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            return l;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (hostBox.Text.Length == 0) hostBox.Focus();
            else if (passwordBox.Text.Length > 0) connectButton.Focus();
            else passwordBox.Focus();
        }

        void BeginConnect()
        {
            if (connecting) return;
            var o = new ConnectOptions();
            o.HostText = hostBox.Text.Trim();
            try { ConnectOptions.ParseHost(o.HostText, out o.Host, out o.Port); }
            catch (FormatException ex) { statusLabel.Text = ex.Message; return; }
            o.Username = userBox.Text.Trim();
            o.Password = passwordBox.Text;
            o.ViewOnly = viewOnlyBox.Checked;
            o.Shared = sharedBox.Checked;
            o.Scale = scaleBox.Checked;
            o.LowColor = lowColorBox.Checked;

            connecting = true;
            SetInputsEnabled(false);
            statusLabel.ForeColor = SystemColors.ControlText;
            statusLabel.Text = "Connecting to " + o.Host + ":" + o.Port + "...";

            var t = new Thread(() =>
            {
                var c = new RfbClient();
                Exception error = null;
                try { c.Connect(o.Host, o.Port, o.Username, o.Password, o.Shared, o.LowColor); }
                catch (Exception ex) { error = ex; }
                if (error != null) c.Dispose();
                try { BeginInvoke(new Action(() => ConnectFinished(c, o, error))); }
                catch (InvalidOperationException) { if (error == null) c.Dispose(); } // dialog already closed
            });
            t.IsBackground = true;
            t.Start();
        }

        void ConnectFinished(RfbClient c, ConnectOptions o, Exception error)
        {
            connecting = false;
            if (IsDisposed || !Visible)
            {
                if (error == null) c.Dispose();
                return;
            }
            if (error != null)
            {
                SetInputsEnabled(true);
                statusLabel.ForeColor = Color.Firebrick;
                statusLabel.Text = "Could not connect to " + o.Host + ":" + o.Port + Environment.NewLine +
                    (error.InnerException != null ? error.InnerException.Message : error.Message);
                return;
            }
            SaveHistory(o.HostText);
            try { Directory.CreateDirectory(SettingsDir); File.WriteAllText(UserFile, o.Username); } catch { }
            Client = c;
            Options = o;
            DialogResult = DialogResult.OK;
            Close();
        }

        void SetInputsEnabled(bool on)
        {
            hostBox.Enabled = on;
            userBox.Enabled = on;
            passwordBox.Enabled = on;
            viewOnlyBox.Enabled = on;
            sharedBox.Enabled = on;
            scaleBox.Enabled = on;
            lowColorBox.Enabled = on;
            connectButton.Enabled = on;
            savedList.Enabled = on;
            UpdateListButtons();
        }

        static List<string> LoadHistory()
        {
            var list = new List<string>();
            try
            {
                if (File.Exists(HistoryFile))
                    foreach (string line in File.ReadAllLines(HistoryFile))
                        if (line.Trim().Length > 0 && !list.Contains(line.Trim())) list.Add(line.Trim());
            }
            catch { }
            return list;
        }

        static void SaveHistory(string host)
        {
            try
            {
                var list = LoadHistory();
                list.Remove(host);
                list.Insert(0, host);
                if (list.Count > 15) list.RemoveRange(15, list.Count - 15);
                Directory.CreateDirectory(SettingsDir);
                File.WriteAllLines(HistoryFile, list.ToArray());
            }
            catch { }
        }
    }
}
