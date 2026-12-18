using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace LegendaTV
{
    sealed class MainForm : Form, IReporter
    {
        const string VideoHelp = "Use se a TV toca o som com a tela preta (vídeos HEVC/x265).";

        readonly Theme theme;
        readonly List<Font> fonts = new List<Font>();
        readonly Font strongFont;
        readonly Icon appIcon;
        readonly Header header;
        readonly DropZone dropZone;
        readonly Card optionsCard;
        readonly ToggleSwitch mkvToggle;
        readonly ToggleSwitch audioToggle;
        readonly ToggleSwitch videoToggle;
        readonly ToggleSwitch removeSrtToggle;
        readonly Card progressCard;
        readonly Label statusTitle;
        readonly Label statusDetail;
        readonly FlatButton startButton;
        readonly FlatButton cancelButton;
        readonly SlimProgress progressBar;
        readonly StatsStrip stats;
        readonly Panel divider;
        readonly RichTextBox logBox;
        string folder;
        Processor processor;
        bool cancelling;
        bool closeRequested;
        bool showStats;
        bool arranging;

        public MainForm(string initialFolder, Theme theme)
        {
            this.theme = theme;
            Font body = AddFont(Ui.CreateFont(9.75f, FontStyle.Regular, "Segoe UI"));
            Font small = AddFont(Ui.CreateFont(9f, FontStyle.Regular, "Segoe UI"));
            strongFont = AddFont(Ui.CreateFont(9.75f, FontStyle.Bold, "Segoe UI Semibold"));
            Font statusFont = AddFont(Ui.CreateFont(11.25f, FontStyle.Bold, "Segoe UI Semibold"));
            Font titleFont = AddFont(Ui.CreateFont(18f, FontStyle.Bold, "Segoe UI Semibold"));
            Font statFont = AddFont(Ui.CreateFont(16f, FontStyle.Bold, "Segoe UI Semibold"));
            Font iconFont = Ui.CreateIconFont(16f);
            if (iconFont != null) fonts.Add(iconFont);

            // Builds without LEGENDATV_VERSION are 0.0.0 and show just the name.
            string version = Application.ProductVersion;
            Text = version == "0.0.0" ? "LegendaTV" : "LegendaTV " + version;
            Font = body;
            BackColor = theme.Background;
            ForeColor = theme.Text;
            appIcon = Ui.LoadAppIcon();
            if (appIcon != null) Icon = appIcon;
            DoubleBuffered = true;
            StartPosition = FormStartPosition.CenterScreen;
            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Size chrome = SizeFromClientSize(Size.Empty);
            // Room for two rows of options and a few log lines, but never taller than the screen.
            MinimumSize = SizeFromClientSize(new Size(Ui.S(600), Math.Min(Ui.S(600), area.Height - chrome.Height)));
            ClientSize = new Size(Math.Min(Ui.S(800), area.Width - chrome.Width), Math.Min(Ui.S(720), area.Height - chrome.Height));

            header = new Header(theme)
            {
                Text = "LegendaTV",
                Font = titleFont,
                SubtitleFont = body,
                Subtitle = "Deixa uma única legenda em português em cada vídeo, pronta para assistir na TV.",
            };

            dropZone = new DropZone(theme) { Font = strongFont, DetailFont = small, IconFont = iconFont, TabIndex = 0 };
            dropZone.Browse += OnBrowse;

            mkvToggle = new ToggleSwitch(theme)
            {
                Text = "Salvar como .mkv",
                Description = "Recomendado: TVs antigas mostram melhor a legenda em .mkv.",
                Checked = true,
                Font = strongFont,
                DescriptionFont = small,
                TabIndex = 0,
            };
            audioToggle = new ToggleSwitch(theme)
            {
                Text = "Converter o áudio para AAC estéreo",
                Description = "Use se a TV mostra a imagem mas fica sem som (áudio AC3, DTS ou 5.1).",
                Font = strongFont,
                DescriptionFont = small,
                TabIndex = 1,
            };
            videoToggle = new ToggleSwitch(theme)
            {
                Text = "Converter o vídeo para H.264",
                Description = VideoHelp + " Demora mais.",
                Font = strongFont,
                DescriptionFont = small,
                TabIndex = 2,
            };
            removeSrtToggle = new ToggleSwitch(theme)
            {
                Text = "Remover o .srt depois",
                Description = "O .srt vai para a Lixeira quando a legenda já está no vídeo, conferida.",
                Font = strongFont,
                DescriptionFont = small,
                TabIndex = 3,
            };
            optionsCard = new Card(theme) { TabIndex = 1 };
            optionsCard.Controls.AddRange(new Control[] { mkvToggle, audioToggle, videoToggle, removeSrtToggle });
            Remember(mkvToggle, "SaveAsMkv");
            Remember(audioToggle, "ConvertAudio");
            Remember(videoToggle, "ConvertVideo");
            Remember(removeSrtToggle, "RemoveSubtitles");

            statusTitle = new Label { AutoEllipsis = true, UseMnemonic = false, Font = statusFont };
            statusDetail = new Label { AutoEllipsis = true, UseMnemonic = false, ForeColor = theme.Muted };
            startButton = new FlatButton(theme, true) { Text = "Processar", Font = strongFont, BackColor = theme.Surface, TabIndex = 0 };
            startButton.Click += OnStart;
            cancelButton = new FlatButton(theme, false) { Text = "Cancelar", Font = strongFont, BackColor = theme.Surface, TabIndex = 1, Visible = false };
            cancelButton.Click += OnCancel;
            progressBar = new SlimProgress(theme);
            stats = new StatsStrip(theme) { Font = small, ValueFont = statFont, Visible = false };
            divider = new Panel { BackColor = theme.Border };
            logBox = new RichTextBox
            {
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = theme.Surface,
                ForeColor = theme.Text,
                DetectUrls = false,
                ScrollBars = RichTextBoxScrollBars.Vertical,
                TabIndex = 2,
                AccessibleName = "Registro",
            };
            if (theme.IsDark) logBox.HandleCreated += (sender, e) => Native.UseDarkScrollBars(logBox.Handle);
            progressCard = new Card(theme) { TabIndex = 2 };
            progressCard.Controls.AddRange(new Control[] { statusTitle, statusDetail, startButton, cancelButton, progressBar, stats, divider, logBox });

            Controls.AddRange(new Control[] { header, dropZone, optionsCard, progressCard });
            AcceptButton = startButton;
            EnableDrop(this);
            SetFolder(initialFolder);
            Arrange();
        }

        // Opens with the option as it was last left (its default the first time) and saves each change at once.
        static void Remember(ToggleSwitch toggle, string name)
        {
            toggle.Checked = Settings.Get(name, toggle.Checked);
            toggle.CheckedChanged += (sender, e) => Settings.Set(name, toggle.Checked);
        }

        Font AddFont(Font font)
        {
            fonts.Add(font);
            return font;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (theme.IsDark) Native.UseDarkTitleBar(Handle);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            AppendLog("O andamento de cada vídeo aparece aqui.");
            ShowVideoEncoder();
            // With a folder already given (dropped on the .exe), Enter starts right away.
            if (folder != null) ActiveControl = startButton;
        }

        // Tests the graphics card in the background and says on the H.264 option who will convert.
        void ShowVideoEncoder()
        {
            string ffmpeg = Processor.FindTool("ffmpeg");
            if (ffmpeg == null) return;
            new Thread(() =>
            {
                VideoEncoder encoder = Processor.DetectEncoder(ffmpeg);
                Post(() =>
                {
                    videoToggle.Description = encoder.OnGraphicsCard
                        ? VideoHelp + " Converte pela " + encoder.Label + "."
                        : VideoHelp + " Converte pela CPU (sem placa de vídeo compatível), e demora.";
                    Arrange();
                    // A run clears the log and says it for itself.
                    if (processor == null)
                        AppendLog(encoder.OnGraphicsCard
                            ? "A conversão de vídeo vai usar a " + encoder.Label + " (" + encoder.Codec + ")."
                            : "A conversão de vídeo vai usar a CPU (" + encoder.Codec + "): não achei placa de vídeo compatível.");
                });
            }) { IsBackground = true, Name = "LegendaTV encoder" }.Start();
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            Arrange();
        }

        // Top to bottom: header, folder, options, and the progress card, which takes the remaining height.
        void Arrange()
        {
            if (arranging || progressCard == null) return;
            arranging = true;
            try
            {
                int pad = Ui.S(24), inner = Ui.S(16);
                int width = Math.Max(Ui.S(320), ClientSize.Width - 2 * pad);
                header.SetBounds(pad, pad, width, header.MeasureHeight());
                dropZone.SetBounds(pad, header.Bottom + Ui.S(16), width, Ui.S(76));

                // As many option columns as fit with every title whole (and at least 210 px), filled row by row.
                ToggleSwitch[] toggles = { mkvToggle, audioToggle, videoToggle, removeSrtToggle };
                int optionsWidth = width - 2 * inner, columnGap = Ui.S(24), rowGap = Ui.S(12);
                int minColumn = Ui.S(210);
                foreach (ToggleSwitch toggle in toggles) minColumn = Math.Max(minColumn, toggle.MinimumWidth);
                int columns = toggles.Length;
                while (columns > 1 && (optionsWidth - columnGap * (columns - 1)) / columns < minColumn) columns--;
                // Even rows: four options in two rows of two, not three and one.
                int rows = (toggles.Length + columns - 1) / columns;
                columns = (toggles.Length + rows - 1) / rows;
                int column = (optionsWidth - columnGap * (columns - 1)) / columns;
                int y = inner;
                for (int first = 0; first < toggles.Length; first += columns)
                {
                    int count = Math.Min(columns, toggles.Length - first);
                    int rowHeight = 0;
                    for (int i = 0; i < count; i++) rowHeight = Math.Max(rowHeight, toggles[first + i].MeasureHeight(column));
                    for (int i = 0; i < count; i++) toggles[first + i].SetBounds(inner + i * (column + columnGap), y, column, rowHeight);
                    y += rowHeight + rowGap;
                }
                optionsCard.SetBounds(pad, dropZone.Bottom + Ui.S(12), width, y - rowGap + inner);

                int top = optionsCard.Bottom + Ui.S(12);
                progressCard.SetBounds(pad, top, width, Math.Max(Ui.S(200), ClientSize.Height - pad - top));
                ArrangeProgress(width - 2 * inner, inner);
            }
            finally
            {
                arranging = false;
            }
        }

        void ArrangeProgress(int width, int inner)
        {
            int buttonWidth = Math.Max(startButton.PreferredWidth, cancelButton.PreferredWidth), buttonHeight = Ui.S(40);
            int buttonLeft = inner + width - buttonWidth;
            startButton.SetBounds(buttonLeft, inner, buttonWidth, buttonHeight);
            cancelButton.SetBounds(buttonLeft, inner, buttonWidth, buttonHeight);

            int textWidth = Math.Max(0, buttonLeft - Ui.S(16) - inner);
            int titleHeight = statusTitle.Font.Height + Ui.S(2), detailHeight = statusDetail.Font.Height + Ui.S(2);
            int textTop = inner + Math.Max(0, (buttonHeight - titleHeight - detailHeight) / 2);
            statusTitle.SetBounds(inner, textTop, textWidth, titleHeight);
            statusDetail.SetBounds(inner, textTop + titleHeight, textWidth, detailHeight);

            int y = inner + Math.Max(buttonHeight, titleHeight + detailHeight) + Ui.S(14);
            progressBar.SetBounds(inner, y, width, Ui.S(6));
            y = progressBar.Bottom + Ui.S(16);
            if (showStats)
            {
                stats.SetBounds(inner, y, width, stats.MeasureHeight());
                y = stats.Bottom + Ui.S(16);
            }
            divider.SetBounds(inner, y, width, 1);
            y = divider.Bottom + Ui.S(12);
            logBox.SetBounds(inner, y, width, Math.Max(Ui.S(24), progressCard.ClientSize.Height - inner - y));
        }

        void ShowStats(bool show)
        {
            if (showStats == show) return;
            showStats = show;
            stats.Visible = show;
            Arrange();
        }

        void SetStatus(string title, string detail, Color color)
        {
            statusTitle.Text = title;
            statusTitle.ForeColor = color;
            statusDetail.Text = detail;
        }

        void SetFolder(string path)
        {
            folder = path;
            dropZone.Folder = path;
            startButton.Enabled = path != null;
            progressBar.Value = 0;
            ShowStats(false);
            if (path == null)
                SetStatus("Nenhuma pasta escolhida", "Escolha acima a pasta com os filmes e séries.", theme.Text);
            else
                SetStatus("Tudo pronto", "Clique em Processar para deixar a legenda de cada vídeo pronta para a TV.", theme.Text);
        }

        void OnBrowse(object sender, EventArgs e)
        {
            string chosen = FolderPicker.Show(this, "Pasta com os filmes e séries", folder != null && Directory.Exists(folder) ? folder : null);
            if (chosen != null && processor == null) SetFolder(chosen);
        }

        // Every control accepts the drop, so a folder can land anywhere on the window.
        void EnableDrop(Control control)
        {
            control.AllowDrop = true;
            control.DragEnter += OnDragEnter;
            control.DragLeave += OnDragLeave;
            control.DragDrop += OnDragDrop;
            foreach (Control child in control.Controls) EnableDrop(child);
        }

        void OnDragEnter(object sender, DragEventArgs e)
        {
            bool accept = processor == null && DroppedFolder(e) != null;
            e.Effect = accept ? DragDropEffects.Copy : DragDropEffects.None;
            dropZone.DragActive = accept;
        }

        void OnDragLeave(object sender, EventArgs e)
        {
            dropZone.DragActive = false;
        }

        void OnDragDrop(object sender, DragEventArgs e)
        {
            dropZone.DragActive = false;
            string dropped = DroppedFolder(e);
            if (processor != null || dropped == null) return;
            SetFolder(dropped);
            Activate();
        }

        static string DroppedFolder(DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return null;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            return paths != null && paths.Length == 1 && Directory.Exists(paths[0]) ? paths[0] : null;
        }

        void OnStart(object sender, EventArgs e)
        {
            if (processor != null || folder == null) return;
            if (!Directory.Exists(folder))
            {
                MessageBox.Show(this, "A pasta não existe mais. O pendrive ou o disco foi desconectado?", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string ffmpeg = Processor.FindTool("ffmpeg");
            string ffprobe = Processor.FindTool("ffprobe");
            if (ffmpeg == null || ffprobe == null)
            {
                MessageBox.Show(this, "Não encontrei o ffmpeg.exe e o ffprobe.exe. Eles precisam ficar na mesma pasta do LegendaTV.exe.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var options = new Options
            {
                ForceMkv = mkvToggle.Checked,
                ConvertAudio = audioToggle.Checked,
                ConvertVideo = videoToggle.Checked,
                RemoveSubtitles = removeSrtToggle.Checked,
            };
            Processor current = processor = new Processor(ffmpeg, ffprobe, options, this);
            string root = Path.GetFullPath(folder);
            cancelling = false;
            logBox.Clear();
            progressBar.Value = 0;
            ShowStats(false);
            SetStatus("Procurando vídeos…", root, theme.Text);
            SetRunning(true);
            new Thread(() => Work(current, root)) { IsBackground = true, Name = "LegendaTV" }.Start();
        }

        void Work(Processor current, string root)
        {
            Summary summary = null;
            try
            {
                summary = current.Run(root);
            }
            catch (Exception ex)
            {
                Log("✖ Erro inesperado: " + ex.Message);
            }
            Post(() => Finished(summary));
        }

        void Finished(Summary summary)
        {
            processor = null;
            SetRunning(false);
            if (summary == null)
            {
                SetStatus("Parou por um erro", "Veja o registro abaixo.", theme.Danger);
            }
            else
            {
                if (summary.Cancelled)
                    SetStatus("Cancelado", "O vídeo em andamento ficou como estava.", theme.Text);
                else if (summary.Failed > 0)
                    SetStatus("Concluído com problemas", string.Format("{0} vídeo(s) tiveram problema; o motivo está no registro abaixo.", summary.Failed), theme.Warning);
                else if (summary.Done + summary.AlreadyReady == 0)
                    SetStatus("Nenhum vídeo com legenda", "Cada vídeo precisa de um .srt na mesma pasta ou de uma legenda em português.", theme.Warning);
                else
                    SetStatus("Concluído", "Os vídeos estão prontos para copiar para o pendrive.", theme.Success);
                if (!summary.Cancelled) progressBar.Value = SlimProgress.Maximum;
                stats.SetSummary(summary);
                ShowStats(true);
                // The tiles take room from the log. RichEdit applies its new height only when it repaints,
                // so it repaints first; scrolling before that leaves the last lines hidden.
                logBox.Invalidate();
                logBox.Update();
                Native.ScrollToBottom(logBox);
            }
            if (closeRequested) Close();
        }

        void OnCancel(object sender, EventArgs e)
        {
            if (processor == null) return;
            cancelling = true;
            processor.Cancel();
            cancelButton.Enabled = false;
            SetStatus("Cancelando…", "Esperando o vídeo atual parar.", theme.Text);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (processor != null)
            {
                e.Cancel = true;
                if (MessageBox.Show(this, "Parar o processamento e fechar? O vídeo em andamento fica como estava.", Text,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    closeRequested = true;
                    OnCancel(this, EventArgs.Empty);
                }
            }
            base.OnFormClosing(e);
        }

        void SetRunning(bool running)
        {
            dropZone.Enabled = !running;
            mkvToggle.Enabled = !running;
            audioToggle.Enabled = !running;
            videoToggle.Enabled = !running;
            removeSrtToggle.Enabled = !running;
            startButton.Visible = !running;
            cancelButton.Visible = running;
            cancelButton.Enabled = running;
            // While running, focus is nowhere: on Cancelar a second Enter would stop the run it just
            // started, and in the log a text cursor would blink.
            if (running) ActiveControl = null;
            else startButton.Focus();
        }

        // Colors follow the markers Processor puts at the start of its lines.
        void AppendLog(string line)
        {
            string marker = line.TrimStart();
            Color color = theme.Muted;
            Font font = Font;
            if (marker.StartsWith("▶", StringComparison.Ordinal))
            {
                color = theme.Text;
                font = strongFont;
            }
            else if (marker.StartsWith("✔", StringComparison.Ordinal)) color = theme.Success;
            else if (marker.StartsWith("✖", StringComparison.Ordinal)) color = theme.Danger;
            else if (marker.StartsWith("⚠", StringComparison.Ordinal)) color = theme.Warning;

            logBox.SelectionStart = logBox.TextLength;
            logBox.SelectionLength = 0;
            logBox.SelectionColor = color;
            logBox.SelectionFont = font;
            logBox.AppendText(line + "\n");
            Native.ScrollToBottom(logBox);
        }

        protected override void Dispose(bool disposing)
        {
            try
            {
                base.Dispose(disposing);
            }
            finally
            {
                // After the controls that use them are gone.
                if (disposing)
                {
                    foreach (Font font in fonts) font.Dispose();
                    fonts.Clear();
                    if (appIcon != null) appIcon.Dispose();
                }
            }
        }

        // IReporter: called from the worker thread.

        public void Log(string line)
        {
            Post(() => AppendLog(line));
        }

        public void Progress(int index, int count, string file, string stage, double fraction)
        {
            Post(() =>
            {
                if (cancelling) return;
                progressBar.Value = (int)((index + fraction) / count * SlimProgress.Maximum);
                string title = fraction > 0
                    ? string.Format("Vídeo {0} de {1} · {2} {3:0}%", index + 1, count, stage, fraction * 100)
                    : string.Format("Vídeo {0} de {1} · {2}", index + 1, count, stage);
                SetStatus(title, file, theme.Text);
            });
        }

        void Post(Action action)
        {
            try
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke(action);
            }
            catch (InvalidOperationException)
            {
                // The window is going away.
            }
        }
    }
}
