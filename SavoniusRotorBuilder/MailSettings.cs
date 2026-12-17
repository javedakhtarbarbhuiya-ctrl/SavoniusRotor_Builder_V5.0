using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace SavoniusRotor
{
    // ---------- Gmail account for the batch report. Windows encrypts the app password for this user; it never reaches the dashboard page ----------
    class MailSettings
    {
        static readonly string DefaultFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SavoniusRotorBuilder", "mail.txt");
        const long AttachmentLimit = 15L * 1024 * 1024;
        readonly string file;
        public string From = "", To = "", Host = "smtp.gmail.com";
        public int Port = 587;
        public bool Secure = true;
        string locked = "";
        public bool Ready { get { return From.Length > 0 && To.Length > 0 && locked.Length > 0; } }

        public MailSettings(string path = null)
        {
            file = path ?? DefaultFile;
            try { string[] l = File.ReadAllLines(file); if (l.Length >= 3) { From = l[0]; To = l[1]; locked = l[2]; } } catch (IOException) { }
        }

        public void SetPassword(string password) { locked = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser)); }

        public void Save() { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllLines(file, new[] { From, To, locked }); }

        public void Send(string subject, string body, string[] files)
        {
            if (!Ready) throw new InvalidOperationException("email is not set up.");
            string password;
            try { password = Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(locked), null, DataProtectionScope.CurrentUser)); }
            catch (Exception ex) when (ex is CryptographicException || ex is FormatException) { throw new InvalidOperationException("the saved password cannot be read. Enter it again in Email settings."); }
            using (var message = new MailMessage(From, To, subject, body))
            using (var client = new SmtpClient(Host, Port) { EnableSsl = Secure, Timeout = 120000, UseDefaultCredentials = false, Credentials = new NetworkCredential(From, password) })
            {
                long total = 0;
                foreach (string path in files ?? new string[0])
                {
                    long size = new FileInfo(path).Length;
                    if (total + size > AttachmentLimit) { message.Body += "\r\nNot attached because of its size: " + path; continue; }
                    total += size;
                    string name = Path.GetFileName(path);
                    if (name == "SavoniusRotor_results.md") name = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path))) + "_results.md"; // <design>\Report\SavoniusRotor_results.md
                    message.Attachments.Add(new Attachment(path) { Name = name });
                }
                client.Send(message);
            }
        }
    }

    class MailForm : Form
    {
        public MailForm(MailSettings settings)
        {
            Text = "Email settings"; Font = new Font("Segoe UI", 9f); FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; ClientSize = new Size(470, 320);
            var from = Field("Send from (Gmail address)", 12, settings.From, false);
            var password = Field(settings.Ready ? "App password (leave empty to keep the saved one)" : "App password", 66, "", true);
            var to = Field("Send the report to", 120, settings.To, false);
            var help = new LinkLabel { Text = "Use a 16-letter app password, not your normal password. Create one at myaccount.google.com/apppasswords. " +
                "If a university account does not allow it, send from a personal Gmail and put the university address in the last box.", Left = 14, Top = 176, Width = 442, Height = 52 };
            help.LinkArea = new LinkArea(help.Text.IndexOf("myaccount", StringComparison.Ordinal), "myaccount.google.com/apppasswords".Length);
            help.LinkClicked += delegate { System.Diagnostics.Process.Start("https://myaccount.google.com/apppasswords"); };
            var status = new Label { Left = 14, Top = 232, Width = 442, Height = 44 };
            var test = new Button { Text = "Save and send test", Left = 14, Top = 282, Width = 140, Height = 26 };
            var save = new Button { Text = "Save", Left = 286, Top = 282, Width = 80, Height = 26 };
            var close = new Button { Text = "Close", Left = 376, Top = 282, Width = 80, Height = 26, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { help, status, test, save, close });
            AcceptButton = save; CancelButton = close;
            Func<bool> store = delegate
            {
                string sender = from.Text.Trim(), receiver = to.Text.Trim();
                try { new MailAddress(sender); new MailAddress(receiver); }
                catch (Exception) { status.Text = "Enter two valid email addresses."; return false; }
                bool changed = !String.Equals(settings.From, sender, StringComparison.OrdinalIgnoreCase);
                if (password.Text.Length == 0 && (changed || !settings.Ready)) { status.Text = "Enter the app password of this Gmail address."; return false; }
                settings.From = sender; settings.To = receiver;
                if (password.Text.Length > 0) settings.SetPassword(password.Text.Replace(" ", ""));
                try { settings.Save(); } catch (Exception ex) { status.Text = "Could not save: " + ex.Message; return false; }
                password.Text = "";
                return true;
            };
            save.Click += delegate { if (store()) DialogResult = DialogResult.OK; };
            test.Click += async delegate
            {
                if (!store()) return;
                test.Enabled = save.Enabled = false; status.Text = "Sending...";
                string result;
                try { await System.Threading.Tasks.Task.Run(() => settings.Send("Savonius Rotor Builder test", "Email from the builder works.", null)); result = "Sent. Check the inbox and the spam folder."; }
                catch (Exception ex) { result = "Not sent: " + ex.Message; }
                if (IsDisposed) return;
                status.Text = result; test.Enabled = save.Enabled = true;
            };
        }

        TextBox Field(string label, int top, string value, bool secret)
        {
            Controls.Add(new Label { Text = label, Left = 14, Top = top, Width = 442, Height = 18 });
            var box = new TextBox { Left = 14, Top = top + 20, Width = 442, Text = value, UseSystemPasswordChar = secret };
            Controls.Add(box);
            return box;
        }
    }
}
