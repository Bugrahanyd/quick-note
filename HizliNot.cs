// Quick note popup: AltGr+O (Ctrl+Alt+O) opens a one-line box, Enter appends the
// note to notlar.md next to the exe and closes the box, Esc closes without saving.
// Voice: with the box open, AltGr+O starts recording the microphone, AltGr+O again
// stops it and yaziya-cevir.py (local faster-whisper) turns it into text in the box.
// Corrections the user makes to that text are learned into duzeltmeler.txt / sozluk.txt.
// Every saved note also goes to the cloud Studio for the İş Ağacı (Sender below): the
// address with its key is in sunucu.txt (telefon-not.mjs anahtar-pc writes it); without
// internet the note waits in gonderilecek.txt and is sent later.
// Built with the .NET Framework csc (C# 5), see kur.ps1.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace HizliNot
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool created;
            using (var mutex = new Mutex(true, "HizliNot.SingleInstance", out created))
            {
                if (!created) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try { Learner.EnsureFiles(AppDomain.CurrentDomain.BaseDirectory); }
                catch { /* the voice part still works without the word lists */ }
                Sender.Start(AppDomain.CurrentDomain.BaseDirectory);
                var form = new NoteForm();
                Application.Run(new NoteContext(form));
                GC.KeepAlive(mutex);
            }
        }
    }

    internal sealed class NoteContext : ApplicationContext
    {
        private readonly NoteForm form;
        private readonly NotifyIcon tray;

        public NoteContext(NoteForm form)
        {
            this.form = form;
            var menu = new ContextMenuStrip();
            menu.Items.Add("Not yaz (AltGr+O)", null, delegate { form.Open(); });
            menu.Items.Add("Notları aç", null, delegate { form.OpenNotesFile(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Çıkış", null, delegate { ExitThread(); });

            tray = new NotifyIcon();
            tray.Icon = MakeIcon();
            tray.Text = "Hızlı Not (AltGr+O)";
            tray.ContextMenuStrip = menu;
            tray.Visible = true;
            tray.DoubleClick += delegate { form.OpenNotesFile(); };

            if (!form.HotkeyRegistered)
            {
                tray.ShowBalloonTip(5000, "Hızlı Not",
                    "AltGr+O başka bir program tarafından kullanılıyor. Simgeye sağ tıklayarak not yazabilirsin.",
                    ToolTipIcon.Warning);
            }
        }

        protected override void ExitThreadCore()
        {
            tray.Visible = false;
            tray.Dispose();
            form.Shutdown();
            base.ExitThreadCore();
        }

        private static Icon MakeIcon()
        {
            var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var bg = new SolidBrush(Color.FromArgb(20, 20, 22)))
                    g.FillRectangle(bg, 2, 2, 28, 28);
                using (var pen = new Pen(Color.FromArgb(232, 226, 214), 2.5f))
                {
                    g.DrawLine(pen, 8, 11, 24, 11);
                    g.DrawLine(pen, 8, 17, 24, 17);
                    g.DrawLine(pen, 8, 23, 18, 23);
                }
            }
            return Icon.FromHandle(bmp.GetHicon());
        }
    }

    internal sealed class NoteForm : Form
    {
        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_ID = 0x4E4F;
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_NOREPEAT = 0x4000;
        private const uint VK_O = 0x4F;

        private static readonly Color Gold = Color.FromArgb(201, 166, 107);
        private static readonly Color Red = Color.FromArgb(220, 64, 64);
        private static readonly Color Dark = Color.FromArgb(20, 20, 22);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private enum VoiceState { Idle, Listening, Transcribing }

        private readonly TextBox box;
        private readonly Label status;
        private readonly System.Windows.Forms.Timer ticker;
        private readonly string dir;
        private readonly string notesPath;
        public bool HotkeyRegistered { get; private set; }

        private VoiceState state = VoiceState.Idle;
        private DateTime stateSince;
        private DateTime noteUntil;
        private string wavPath;
        private int generation;
        private Transcriber.Job job;

        // Learning: the box text right after the last voice insertion, which of its words
        // came from the voice, and rules found from edits made before a later insertion.
        private string voiceBaseline;
        private List<int[]> voiceRanges = new List<int[]>();
        private readonly List<KeyValuePair<string, string>> pendingRules = new List<KeyValuePair<string, string>>();

        public NoteForm()
        {
            dir = AppDomain.CurrentDomain.BaseDirectory;
            notesPath = Path.Combine(dir, "notlar.md");

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Gold;
            Padding = new Padding(2);
            Size = new Size(680, 64);
            KeyPreview = true;

            var inner = new Panel();
            inner.Dock = DockStyle.Fill;
            inner.BackColor = Dark;
            inner.Padding = new Padding(16, 14, 16, 10);
            Controls.Add(inner);

            box = new TextBox();
            box.Dock = DockStyle.Fill;
            box.BorderStyle = BorderStyle.None;
            box.BackColor = Dark;
            box.ForeColor = Color.FromArgb(232, 226, 214);
            box.Font = new Font("Segoe UI", 15f);
            box.KeyDown += OnBoxKeyDown;
            inner.Controls.Add(box);

            status = new Label();
            status.Dock = DockStyle.Right;
            status.AutoSize = false;
            status.Width = 210;
            status.TextAlign = ContentAlignment.MiddleRight;
            status.Font = new Font("Segoe UI", 11f);
            status.BackColor = Dark;
            status.Visible = false;
            inner.Controls.Add(status);
            box.BringToFront();

            ticker = new System.Windows.Forms.Timer();
            ticker.Interval = 250;
            ticker.Tick += delegate { UpdateStatus(); };

            Deactivate += delegate
            {
                // While recording or transcribing the box stays up so the state stays visible.
                if (state == VoiceState.Idle) Hide();
            };

            // Create the window handle without showing the form, then grab the hotkey.
            IntPtr handle = Handle;
            HotkeyRegistered = RegisterHotKey(handle, HOTKEY_ID, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_O);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID)
            {
                OnHotkey();
                return;
            }
            base.WndProc(ref m);
        }

        private void OnHotkey()
        {
            if (!Visible)
            {
                Open();
                return;
            }
            if (state == VoiceState.Idle) StartListening();
            else if (state == VoiceState.Listening) StopAndTranscribe();
            // Transcribing: wait for the text.
        }

        public void Open()
        {
            var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(screen.Left + (screen.Width - Width) / 2, screen.Top + screen.Height / 4);
            Show();
            FocusBox();
            box.SelectAll();
        }

        private void FocusBox()
        {
            Activate();
            SetForegroundWindow(Handle);
            box.Focus();
        }

        // ---- voice -------------------------------------------------------------

        private void StartListening()
        {
            wavPath = Path.Combine(Path.GetTempPath(), "hizlinot-ses-" + DateTime.Now.Ticks + ".wav");
            string error = Recorder.Start();
            if (error != null)
            {
                ShowNote("Mikrofon açılamadı: " + error, Red);
                return;
            }
            // Load the model while the user speaks, so only the transcription is left at the end.
            job = Transcriber.Prepare(dir);
            SetState(VoiceState.Listening);
            FocusBox();
            box.SelectionStart = box.TextLength;
        }

        private void StopAndTranscribe()
        {
            string error = Recorder.StopAndSave(wavPath);
            if (error != null)
            {
                DeleteWav(wavPath);
                if (job != null) job.Cancel();
                job = null;
                SetState(VoiceState.Idle);
                ShowNote("Kayıt alınamadı: " + error, Red);
                return;
            }
            int recordedSeconds = (int)(DateTime.Now - stateSince).TotalSeconds;
            SetState(VoiceState.Transcribing);
            int myGeneration = ++generation;
            string wav = wavPath;
            if (job == null) job = Transcriber.Prepare(dir);
            Transcriber.Finish(job, wav, recordedSeconds, delegate(string text, string err)
            {
                DeleteWav(wav);
                try
                {
                    BeginInvoke(new Action(delegate { OnTranscribed(myGeneration, text, err); }));
                }
                catch (InvalidOperationException) { /* form already gone */ }
            });
        }

        private void OnTranscribed(int myGeneration, string text, string error)
        {
            if (myGeneration != generation || state != VoiceState.Transcribing) return; // cancelled
            job = null;
            SetState(VoiceState.Idle);
            if (!Visible) Open();
            FocusBox();

            if (error != null)
            {
                ShowNote("Çeviremedim: " + error, Red);
            }
            else if (text.Length == 0)
            {
                ShowNote("Ses duyulmadı", Gold);
            }
            else
            {
                InsertVoiceText(text);
            }
            box.SelectionStart = box.TextLength;
            box.SelectionLength = 0;
        }

        private void InsertVoiceText(string text)
        {
            string current = box.Text;
            if (voiceBaseline != null && current != voiceBaseline)
            {
                // The earlier voice text was edited: keep what was learned, track only the new part.
                pendingRules.AddRange(Learner.FindRules(voiceBaseline, voiceRanges, current));
                voiceRanges = new List<int[]>();
            }
            else if (voiceBaseline == null)
            {
                voiceRanges = new List<int[]>();
            }
            string joined = current.Length > 0 && !char.IsWhiteSpace(current[current.Length - 1])
                ? current + " " + text
                : current + text;
            voiceRanges.Add(new[] { Learner.Tokenize(current).Count, Learner.Tokenize(joined).Count });
            box.Text = joined;
            voiceBaseline = joined;
        }

        private void CancelVoice()
        {
            if (state == VoiceState.Listening)
            {
                Recorder.Discard();
                DeleteWav(wavPath);
            }
            else if (state == VoiceState.Transcribing)
            {
                generation++;
            }
            if (job != null) job.Cancel();
            job = null;
            SetState(VoiceState.Idle);
        }

        private void ResetVoiceTracking()
        {
            voiceBaseline = null;
            voiceRanges = new List<int[]>();
            pendingRules.Clear();
        }

        private void SetState(VoiceState next)
        {
            state = next;
            stateSince = DateTime.Now;
            noteUntil = DateTime.MinValue;
            BackColor = next == VoiceState.Listening ? Red : Gold;
            UpdateStatus();
            if (next == VoiceState.Idle) ticker.Stop(); else ticker.Start();
        }

        private void ShowNote(string message, Color color)
        {
            status.Text = message;
            status.ForeColor = color;
            status.Visible = true;
            noteUntil = DateTime.Now.AddSeconds(4);
            ticker.Start();
        }

        private void UpdateStatus()
        {
            int seconds = (int)(DateTime.Now - stateSince).TotalSeconds;
            if (state == VoiceState.Listening)
            {
                status.Text = "● Dinliyorum " + (seconds / 60) + ":" + (seconds % 60).ToString("00");
                status.ForeColor = Red;
                status.Visible = true;
            }
            else if (state == VoiceState.Transcribing)
            {
                status.Text = "Yazıya çeviriyorum… " + seconds + " sn";
                status.ForeColor = Gold;
                status.Visible = true;
            }
            else if (DateTime.Now >= noteUntil)
            {
                status.Visible = false;
                ticker.Stop();
            }
        }

        private static void DeleteWav(string path)
        {
            try { if (path != null && File.Exists(path)) File.Delete(path); }
            catch { /* temp file, Windows cleans it up later */ }
        }

        // ---- keys and saving ---------------------------------------------------

        private void OnBoxKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                if (state == VoiceState.Listening) { StopAndTranscribe(); return; }
                if (state == VoiceState.Transcribing) return;
                string text = box.Text.Trim();
                if (text.Length > 0)
                {
                    try
                    {
                        Save(text);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Not kaydedilemedi: " + ex.Message, "Hızlı Not",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    Learn(text);
                    box.Clear();
                }
                ResetVoiceTracking();
                Hide();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                CancelVoice();
                box.Clear();
                ResetVoiceTracking();
                Hide();
            }
        }

        private void Learn(string saved)
        {
            if (voiceBaseline == null) return;
            try
            {
                var rules = new List<KeyValuePair<string, string>>(pendingRules);
                rules.AddRange(Learner.FindRules(voiceBaseline, voiceRanges, saved));
                Learner.Commit(dir, rules);
            }
            catch { /* learning is a bonus; the note itself is already saved */ }
        }

        private void Save(string text)
        {
            var utf8 = new UTF8Encoding(false);
            if (!File.Exists(notesPath))
            {
                File.WriteAllText(notesPath,
                    "# Hızlı notlar\n\n" +
                    "AltGr+O ile yazılır. [ ] açık iş, [x] bitti.\n\n", utf8);
            }
            string line = "- [ ] " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " | " +
                          text.Replace("\r", " ").Replace("\n", " ") + "\n";
            File.AppendAllText(notesPath, line, utf8);
            try { Sender.Enqueue(text.Replace("\r", " ").Replace("\n", " "), DateTime.Now); }
            catch { /* the note is in notlar.md; the tree can do without it */ }
        }

        public void OpenNotesFile()
        {
            if (!File.Exists(notesPath)) Save("(ilk not) Hızlı Not kuruldu");
            Process.Start("notepad.exe", "\"" + notesPath + "\"");
        }

        public void Shutdown()
        {
            CancelVoice();
            if (HotkeyRegistered) UnregisterHotKey(Handle, HOTKEY_ID);
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Closing the box from Alt+F4 only hides it; the app keeps running in the tray.
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                if (state == VoiceState.Idle) Hide();
                return;
            }
            base.OnFormClosing(e);
        }
    }

    // Sends saved notes to the cloud Studio (lib/telefon-not.mjs, /not/p/<key>/ekle) so they
    // land in the İş Ağacı. Queue: gonderilecek.txt, one note per line "id<TAB>time<TAB>text";
    // a note leaves the queue once the Studio took it (or refused it for good). The id makes a
    // resend count once. Tried at once, at start and every two minutes while something waits.
    internal static class Sender
    {
        private const string AddressFile = "sunucu.txt";
        private const string QueueFile = "gonderilecek.txt";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static readonly object FileLock = new object();
        private static string dir;
        private static System.Threading.Timer timer;
        private static int running;

        public static void Start(string folder)
        {
            dir = folder;
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }
            catch { /* older framework: the default may still work */ }
            timer = new System.Threading.Timer(delegate { Kick(); }, null, 5000, 120000);
        }

        private static string Address()
        {
            string file = Path.Combine(dir, AddressFile);
            if (!File.Exists(file)) return null;
            string address = File.ReadAllText(file, Utf8).Trim();
            return address.StartsWith("https://") || address.StartsWith("http://127.0.0.1") ? address : null;
        }

        public static void Enqueue(string text, DateTime when)
        {
            if (dir == null || Address() == null) return;
            string line = Guid.NewGuid().ToString("N") + "\t" +
                          when.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) + "\t" +
                          text.Replace("\t", " ").Replace("\r", " ").Replace("\n", " ") + "\n";
            lock (FileLock) File.AppendAllText(Path.Combine(dir, QueueFile), line, Utf8);
            Kick();
        }

        public static void Kick()
        {
            if (dir == null || Interlocked.Exchange(ref running, 1) == 1) return;
            var thread = new Thread(delegate()
            {
                try { Flush(); }
                catch { /* next round */ }
                finally { Interlocked.Exchange(ref running, 0); }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        private static void Flush()
        {
            string address = Address();
            string queue = Path.Combine(dir, QueueFile);
            if (address == null) return;
            string[] lines;
            lock (FileLock)
            {
                if (!File.Exists(queue)) return;
                lines = File.ReadAllLines(queue, Utf8);
            }
            var done = new HashSet<string>();
            foreach (string line in lines)
            {
                string[] parts = line.Split(new[] { '\t' }, 3);
                if (parts.Length < 3) { done.Add(line); continue; }
                int status = Post(address, parts[0], parts[1], parts[2]);
                if (status == 200 || (status >= 400 && status < 500 && status != 401 && status != 429)) done.Add(line);
                else break; // no internet, wrong key or server trouble: keep the order, try later
            }
            if (done.Count == 0) return;
            lock (FileLock)
            {
                var left = new List<string>();
                foreach (string line in File.ReadAllLines(queue, Utf8))
                    if (!done.Contains(line)) left.Add(line);
                if (left.Count == 0) File.Delete(queue);
                else File.WriteAllText(queue, string.Join("\n", left) + "\n", Utf8);
            }
        }

        /// <summary>The HTTP status, or 0 without an answer.</summary>
        private static int Post(string address, string id, string at, string text)
        {
            byte[] body = Utf8.GetBytes("not=" + Uri.EscapeDataString(text) + "&at=" + Uri.EscapeDataString(at) + "&id=" + Uri.EscapeDataString(id));
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(address);
                request.Method = "POST";
                request.ContentType = "application/x-www-form-urlencoded; charset=utf-8";
                request.ContentLength = body.Length;
                request.Timeout = 20000;
                request.ReadWriteTimeout = 20000;
                using (Stream stream = request.GetRequestStream()) stream.Write(body, 0, body.Length);
                using (var response = (HttpWebResponse)request.GetResponse()) return (int)response.StatusCode;
            }
            catch (WebException ex)
            {
                var response = ex.Response as HttpWebResponse;
                int status = response != null ? (int)response.StatusCode : 0;
                if (response != null) response.Close();
                return status;
            }
            catch
            {
                return 0;
            }
        }
    }

    // Microphone recording through winmm MCI: 16 kHz, mono, 16-bit PCM WAV.
    internal static class Recorder
    {
        private const string Alias = "hizlinotses";

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern int mciSendString(string command, StringBuilder returnValue, int returnLength, IntPtr callback);

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern bool mciGetErrorString(int error, StringBuilder text, int length);

        private static string Send(string command)
        {
            int result = mciSendString(command, null, 0, IntPtr.Zero);
            if (result == 0) return null;
            var text = new StringBuilder(256);
            return mciGetErrorString(result, text, text.Capacity) ? text.ToString() : "MCI hata " + result;
        }

        public static string Start()
        {
            Send("close " + Alias);
            string error = Send("open new type waveaudio alias " + Alias);
            if (error == null)
                error = Send("set " + Alias + " time format ms bitspersample 16 channels 1 samplespersec 16000 bytespersec 32000 alignment 2");
            if (error == null) error = Send("record " + Alias);
            if (error != null) Send("close " + Alias);
            return error;
        }

        public static string StopAndSave(string path)
        {
            string error = Send("stop " + Alias);
            if (error == null) error = Send("save " + Alias + " \"" + path + "\"");
            Send("close " + Alias);
            if (error == null && !File.Exists(path)) error = "ses dosyası yazılmadı";
            return error;
        }

        public static void Discard()
        {
            Send("stop " + Alias);
            Send("close " + Alias);
        }
    }

    // Runs yaziya-cevir.py (local faster-whisper) once per voice note. Prepare starts it with
    // --bekle when recording starts, so the model loads while the user speaks; Finish then
    // hands it the WAV path and waits for the text off the UI thread.
    internal static class Transcriber
    {
        // A run that hangs is stopped after this many seconds plus 1.5 times the recording's
        // length. 2026-11-25, large-v3-turbo beam 5 on this PC: load 4-8 s (while recording),
        // then ~0.6 s per second of speech, up to ~1.2 s when other programs load the CPU.
        private const int TimeoutBaseSeconds = 90;

        public sealed class Job
        {
            internal Process Process;
            internal string StartError;
            internal bool Cancelled;
            internal readonly StringBuilder Output = new StringBuilder();
            internal readonly StringBuilder Errors = new StringBuilder();

            public void Cancel()
            {
                lock (this)
                {
                    Cancelled = true;
                    try { if (Process != null && !Process.HasExited) Process.Kill(); }
                    catch { /* already exiting or disposed */ }
                }
            }
        }

        public static Job Prepare(string dir)
        {
            var job = new Job();
            string python = FindPython();
            if (python == null)
            {
                job.StartError = "Python bulunamadı";
                return job;
            }
            var info = new ProcessStartInfo(python,
                "-I \"" + Path.Combine(dir, "yaziya-cevir.py") + "\" --bekle");
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardInput = true;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.StandardOutputEncoding = Encoding.UTF8;
            info.StandardErrorEncoding = Encoding.UTF8;
            info.WorkingDirectory = dir;
            try
            {
                var process = new Process();
                process.StartInfo = info;
                process.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data != null) lock (job.Output) job.Output.AppendLine(e.Data);
                };
                process.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data != null) lock (job.Errors) job.Errors.AppendLine(e.Data);
                };
                process.Start();
                job.Process = process;
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                // Other programs often keep the CPU busy; the user is waiting on this one.
                try { process.PriorityClass = ProcessPriorityClass.AboveNormal; }
                catch { /* normal priority still works */ }
            }
            catch (Exception ex)
            {
                job.StartError = ex.Message;
            }
            return job;
        }

        public static void Finish(Job job, string wav, int recordedSeconds, Action<string, string> done)
        {
            var thread = new Thread(delegate()
            {
                string error;
                string text = Run(job, wav, recordedSeconds, out error);
                if (!job.Cancelled) done(text, error);
            });
            thread.IsBackground = true;
            thread.Start();
        }

        private static string Run(Job job, string wav, int recordedSeconds, out string error)
        {
            error = null;
            if (job.StartError != null)
            {
                error = job.StartError;
                return "";
            }
            Process process = job.Process;
            try
            {
                try
                {
                    // Raw bytes, not the StandardInput writer: that one uses the console code page.
                    byte[] line = new UTF8Encoding(false).GetBytes(wav + "\n");
                    Stream input = process.StandardInput.BaseStream;
                    input.Write(line, 0, line.Length);
                    input.Flush();
                    process.StandardInput.Close();
                }
                catch (IOException) { /* it already ended; its exit code and stderr say why */ }

                int seconds = TimeoutBaseSeconds + Math.Max(0, recordedSeconds) * 3 / 2;
                if (!process.WaitForExit(seconds * 1000))
                {
                    try { process.Kill(); }
                    catch { /* ended just now */ }
                    error = "çok uzun sürdü, durdurdum";
                    return "";
                }
                process.WaitForExit(); // lets the output readers finish
                if (job.Cancelled) return "";
                if (process.ExitCode != 0)
                {
                    lock (job.Errors) error = LastLine(job.Errors.ToString());
                    if (error.Length == 0) error = "çıkış kodu " + process.ExitCode;
                    return "";
                }
                lock (job.Output) return job.Output.ToString().Trim();
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return "";
            }
            finally
            {
                lock (job) process.Dispose();
            }
        }

        private static string LastLine(string text)
        {
            string[] lines = text.Trim().Split('\n');
            string last = lines[lines.Length - 1].Trim();
            return last.Length > 120 ? last.Substring(0, 120) : last;
        }

        public static string FindPython()
        {
            foreach (string part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    string folder = part.Trim().Trim('"');
                    if (folder.Length == 0 || folder.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    string candidate = Path.Combine(folder, "python.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch { /* bad PATH entry */ }
            }
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Python");
            if (Directory.Exists(root))
            {
                string[] versions = Directory.GetDirectories(root, "Python3*");
                Array.Sort(versions);
                for (int i = versions.Length - 1; i >= 0; i--)
                {
                    string candidate = Path.Combine(versions[i], "python.exe");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            return null;
        }
    }

    // Word lists for the voice notes and learning from the user's corrections.
    internal static class Learner
    {
        public const string WordsFile = "sozluk.txt";
        public const string FixesFile = "duzeltmeler.txt";

        private static readonly CultureInfo Turkish = new CultureInfo("tr-TR");
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        private static readonly string[] DefaultWords =
        {
            "Nightweft", "Nightdle", "ON BİR", "cano", "Claude", "Mürekkep", "Aktar", "Stüdyo",
            "NotebookLM", "dijital üni", "TFT", "Riot", "Instagram", "insta", "Reels", "Shorts",
            "YouTube", "Hydrabon", "ALATURKA", "Suno", "Gemini", "Fable", "GTA 6", "PBE"
        };

        public sealed class Token
        {
            public string Raw;   // the word without punctuation at its edges
            public string Norm;  // lower case, for comparing
        }

        public static void EnsureFiles(string dir)
        {
            string words = Path.Combine(dir, WordsFile);
            if (!File.Exists(words))
            {
                File.WriteAllText(words,
                    "# Hızlı Not sözlüğü. Ses tanıma bu dosyadan bir ipucu metni kurar ve yalnız ~220 parça (token) okur.\n" +
                    "# Nokta, ! ya da ? ile biten satır CÜMLEDİR (kelimelerini içeren doğal Türkçe cümle, en önemlisi en üstte).\n" +
                    "# Diğer satırlar tek kelime ya da ifadedir; düzelttiklerin buraya kendiliğinden eklenir (en yenisi en altta).\n" +
                    string.Join("\n", DefaultWords) + "\n", Utf8);
            }
            string fixes = Path.Combine(dir, FixesFile);
            if (!File.Exists(fixes))
            {
                File.WriteAllText(fixes,
                    "# Sesten gelen yazıda düzeltmeler: yanlış => doğru (büyük-küçük harf fark etmez, tam kelime).\n" +
                    "Nightwave => Nightweft\n" +
                    "Night weft => Nightweft\n", Utf8);
            }
        }

        public static List<Token> Tokenize(string text)
        {
            var tokens = new List<Token>();
            foreach (string piece in text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                string raw = TrimPunctuation(piece);
                if (raw.Length == 0) continue;
                tokens.Add(new Token { Raw = raw, Norm = Fold(raw) });
            }
            return tokens;
        }

        // Lower case where I/ı/İ/i all meet, so "NIGHTWAVE" and "Nightwave" are the same word.
        private static string Fold(string text)
        {
            return text.ToLower(Turkish).Replace('ı', 'i');
        }

        private static string TrimPunctuation(string word)
        {
            int start = 0, end = word.Length;
            while (start < end && IsEdgeMark(word[start])) start++;
            while (end > start && IsEdgeMark(word[end - 1])) end--;
            return word.Substring(start, end - start);
        }

        private static bool IsEdgeMark(char c)
        {
            return char.IsPunctuation(c) || char.IsSymbol(c);
        }

        // Word-level diff (LCS) of the voice text against what the user saved. Only short
        // replacements (1-3 words for 1-3 words) inside the voice words become rules.
        public static List<KeyValuePair<string, string>> FindRules(string heard, List<int[]> voiceRanges, string saved)
        {
            var rules = new List<KeyValuePair<string, string>>();
            List<Token> a = Tokenize(heard), b = Tokenize(saved);
            int n = a.Count, m = b.Count;
            var lcs = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
                for (int j = m - 1; j >= 0; j--)
                    lcs[i, j] = a[i].Norm == b[j].Norm ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

            int x = 0, y = 0, delStart = 0, insStart = 0;
            while (true)
            {
                bool atEnd = x == n && y == m;
                if (atEnd || (x < n && y < m && a[x].Norm == b[y].Norm))
                {
                    AddRule(rules, a, delStart, x, b, insStart, y, voiceRanges);
                    if (atEnd) break;
                    x++; y++;
                    delStart = x; insStart = y;
                }
                else if (y == m || (x < n && lcs[x + 1, y] >= lcs[x, y + 1])) x++;
                else y++;
            }
            return rules;
        }

        private static void AddRule(List<KeyValuePair<string, string>> rules, List<Token> a, int a0, int a1,
                                    List<Token> b, int b0, int b1, List<int[]> voiceRanges)
        {
            int del = a1 - a0, ins = b1 - b0;
            if (del < 1 || ins < 1 || del > 3 || ins > 3) return; // pure insertions/deletions, long rewrites
            if (del == ins && del > 1)
            {
                // Same number of words on both sides: judge each word pair on its own.
                for (int k = 0; k < del; k++) AddRule(rules, a, a0 + k, a0 + k + 1, b, b0 + k, b0 + k + 1, voiceRanges);
                return;
            }
            for (int i = a0; i < a1; i++)
                if (!InRanges(i, voiceRanges)) return;             // a typed word, not a voice word

            var wrongWords = new List<string>();
            var rightWords = new List<string>();
            for (int i = a0; i < a1; i++) wrongWords.Add(a[i].Raw);
            for (int j = b0; j < b1; j++) rightWords.Add(b[j].Raw);

            // "Nightwave'e" -> "Nightweft'e": learn the stem, not the suffix.
            string wrongSuffix = Suffix(wrongWords[wrongWords.Count - 1]);
            string rightSuffix = Suffix(rightWords[rightWords.Count - 1]);
            if (wrongSuffix != null && rightSuffix != null &&
                string.Equals(wrongSuffix, rightSuffix, StringComparison.OrdinalIgnoreCase))
            {
                wrongWords[wrongWords.Count - 1] = StripSuffix(wrongWords[wrongWords.Count - 1]);
                rightWords[rightWords.Count - 1] = StripSuffix(rightWords[rightWords.Count - 1]);
            }
            string wrong = string.Join(" ", wrongWords);
            string right = string.Join(" ", rightWords);
            if (wrong.Length == 0 || right.Length == 0) return;

            string wrongLetters = Letters(wrong, true), rightLetters = Letters(right, true);
            if (wrongLetters == rightLetters) return;                    // only punctuation or case changed
            if (Letters(wrong, false).Length < 3) return;                // "ve", "de": too common to rewrite
            if (Similarity(Letters(wrong, false), Letters(right, false)) < 0.4) return; // a rewording, not a mishearing
            foreach (var rule in rules)
                if (string.Equals(rule.Key, wrong, StringComparison.OrdinalIgnoreCase)) return;
            rules.Add(new KeyValuePair<string, string>(wrong, right));
        }

        private static bool InRanges(int index, List<int[]> ranges)
        {
            foreach (int[] range in ranges)
                if (index >= range[0] && index < range[1]) return true;
            return false;
        }

        private static int ApostropheAt(string word)
        {
            return Math.Max(word.LastIndexOf('\''), word.LastIndexOf('’'));
        }

        private static string Suffix(string word)
        {
            int at = ApostropheAt(word);
            return at > 0 && at < word.Length - 1 ? word.Substring(at + 1) : null;
        }

        private static string StripSuffix(string word)
        {
            return word.Substring(0, ApostropheAt(word));
        }

        // Lower-case letters and digits only; keepSpaces keeps single spaces between words.
        private static string Letters(string text, bool keepSpaces)
        {
            var sb = new StringBuilder();
            foreach (char c in Fold(text))
            {
                if (char.IsLetterOrDigit(c)) sb.Append(c);
                else if (keepSpaces && char.IsWhiteSpace(c) && sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
            }
            return sb.ToString().Trim();
        }

        private static double Similarity(string s, string t)
        {
            if (s.Length == 0 || t.Length == 0) return 0;
            var d = new int[s.Length + 1, t.Length + 1];
            for (int i = 0; i <= s.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= t.Length; j++) d[0, j] = j;
            for (int i = 1; i <= s.Length; i++)
                for (int j = 1; j <= t.Length; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1),
                                       d[i - 1, j - 1] + (s[i - 1] == t[j - 1] ? 0 : 1));
            return 1.0 - (double)d[s.Length, t.Length] / Math.Max(s.Length, t.Length);
        }

        private static string Key(string text)
        {
            return string.Join(" ", Fold(text).Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        }

        // Appends new rules to duzeltmeler.txt and their right-hand side to sozluk.txt.
        // A rule whose wrong side is already there is not written again.
        public static List<string> Commit(string dir, List<KeyValuePair<string, string>> rules)
        {
            var added = new List<string>();
            if (rules.Count == 0) return added;
            EnsureFiles(dir);
            string fixesPath = Path.Combine(dir, FixesFile);
            string wordsPath = Path.Combine(dir, WordsFile);

            var knownWrong = new HashSet<string>();
            foreach (string line in File.ReadAllLines(fixesPath, Encoding.UTF8))
            {
                int at = line.IndexOf("=>", StringComparison.Ordinal);
                if (at > 0 && !line.TrimStart().StartsWith("#")) knownWrong.Add(Key(line.Substring(0, at)));
            }
            var knownWords = new HashSet<string>();
            foreach (string line in File.ReadAllLines(wordsPath, Encoding.UTF8))
                if (!line.TrimStart().StartsWith("#")) knownWords.Add(Key(line));

            var fixesOut = new StringBuilder();
            var wordsOut = new StringBuilder();
            foreach (var rule in rules)
            {
                string wrongKey = Key(rule.Key);
                if (wrongKey.Length == 0 || knownWrong.Contains(wrongKey)) continue;
                knownWrong.Add(wrongKey);
                fixesOut.Append(rule.Key).Append(" => ").Append(rule.Value).Append('\n');
                added.Add(rule.Key + " => " + rule.Value);
                string rightKey = Key(rule.Value);
                if (rightKey.Length > 0 && !knownWords.Contains(rightKey))
                {
                    knownWords.Add(rightKey);
                    wordsOut.Append(rule.Value).Append('\n');
                }
            }
            AppendLines(fixesPath, fixesOut.ToString());
            AppendLines(wordsPath, wordsOut.ToString());
            return added;
        }

        private static void AppendLines(string path, string lines)
        {
            if (lines.Length == 0) return;
            string existing = File.ReadAllText(path, Encoding.UTF8);
            if (existing.Length > 0 && !existing.EndsWith("\n")) lines = "\n" + lines;
            File.AppendAllText(path, lines, Utf8);
        }
    }
}
