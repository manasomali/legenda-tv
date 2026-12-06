using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LegendaTV
{
    sealed class Options
    {
        public bool ForceMkv;
        public bool ConvertAudio;
        public bool ConvertVideo;
        // Send each .srt to the Recycle Bin once it is inside its video(s).
        public bool RemoveSubtitles;
    }

    interface IReporter
    {
        void Log(string line);
        // fraction is how far the current video is (0 to 1) across all its stages, so it only grows.
        void Progress(int index, int count, string file, string stage, double fraction);
    }

    sealed class Summary
    {
        public int Done;
        public int AlreadyReady;
        public int Missing;
        public int Failed;
        public bool Cancelled;
    }

    sealed class StreamInfo
    {
        public int Index;
        public string Type = "";
        public string Codec = "";
        public string Language = "";
        public string Title = "";
        public string PixelFormat = "";
        public string Transfer = "";
        public int Width;
        public int Height;
        public int Channels;
        public int SampleRate;
        public bool Default;
        public bool Forced;
        public bool HearingImpaired;
        public bool AttachedPic;
    }

    sealed class MediaInfo
    {
        public readonly List<StreamInfo> Streams = new List<StreamInfo>();
        public double Duration;

        // Cover art shows up as a video stream; it is never what we mean by "video".
        public List<StreamInfo> Of(string type)
        {
            return Streams.Where(s => s.Type == type && !s.AttachedPic).ToList();
        }
    }

    sealed class Job
    {
        public string Video;
        // null when no .srt matched; then the video's own Portuguese subtitle is kept, if it has one.
        public string Subtitle;
        public string NoSubtitleReason;
        public bool HeaderLogged;
    }

    // An H.264 encoder and its rate settings, which apply to one output video stream at a time.
    sealed class VideoEncoder
    {
        public readonly string Codec;
        // For the window and the log: who does the work, "placa de vídeo NVIDIA" or "CPU".
        public readonly string Label;
        readonly string[] settings;

        public VideoEncoder(string codec, string label, params string[] settings)
        {
            Codec = codec;
            Label = label;
            this.settings = settings;
        }

        public bool OnGraphicsCard
        {
            get { return Codec != "libx264"; }
        }

        // ffmpeg arguments for output video stream n, e.g. "-c:v:0 h264_nvenc -cq:v:0 24".
        public List<string> Args(string n)
        {
            string stream = ":v:" + n;
            var args = new List<string> { "-c" + stream, Codec, "-profile" + stream, "high" };
            for (int i = 0; i + 1 < settings.Length; i += 2)
            {
                args.Add(settings[i] + stream);
                args.Add(settings[i + 1]);
            }
            return args;
        }
    }

    // A failure that only concerns one file: it is logged and the next file goes on.
    sealed class FileProblem : Exception
    {
        public FileProblem(string message) : base(message) { }
    }

    // Makes each video's .srt its only subtitle track or, without an .srt, keeps only the
    // Portuguese subtitle the video already has. Video and audio are stream-copied (re-encoded
    // to H.264 / stereo AAC only when asked and the TV may not play them), the result is checked, and
    // only then does it replace the original.
    sealed class Processor
    {
        enum Result { Done, AlreadyReady, Missing, Cancelled }

        const string TempMarker = ".legendatv-tmp";
        const string SubtitleTitle = "Português (Brasil)";
        const long Fat32Limit = 4L * 1024 * 1024 * 1024 - 1;
        const long MaxSubtitleBytes = 20L * 1024 * 1024;
        const long SpaceMargin = 512L * 1024 * 1024;
        // Shares of a video's progress. Reading an embedded text subtitle and checking the new
        // file each read the whole video; writing reads and writes it, and converting the video
        // takes far longer than either.
        const double ReadShare = 0.2;
        const double WriteShare = 0.7;
        const double ConvertShare = 0.95;
        // H.264 at this quality takes up to about 2.5 times the room of the same HEVC video.
        const long ConvertedSizeFactor = 5;
        const long ConvertedSizeDivisor = 2;

        static readonly string[] VideoExtensions = { ".mkv", ".mp4", ".m4v", ".avi" };
        // Audio TVs and projectors play without a Dolby license or a multichannel decoder: stereo AAC or MP3.
        // AC3, E-AC3, DTS and 5.1 AAC are the usual cases of a picture without sound.
        static readonly HashSet<string> TvAudioCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "aac", "mp3" };
        // Video old TVs decode: 8-bit 4:2:0 H.264 (or an older MPEG codec) up to 1080p, without HDR.
        // HEVC is the usual case of a TV that plays the sound over a black picture.
        static readonly HashSet<string> TvVideoCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "h264", "mpeg4", "mpeg2video", "msmpeg4v3" };
        static readonly HashSet<string> TvPixelFormats = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "yuv420p", "yuvj420p" };
        static readonly HashSet<string> HdrTransfers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "smpte2084", "arib-std-b67" };
        // HDR (PQ or HLG) to SDR BT.709, so the picture is not washed out on an SDR TV.
        const string ToneMapFilter = "zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=tv";
        const string FitFullHdFilter = "scale=w=1920:h=1080:force_original_aspect_ratio=decrease:force_divisible_by=2";
        // Hardware H.264 encoders first; the first that encodes a test clip on this PC is used, else libx264 on the CPU.
        static readonly VideoEncoder[] HardwareEncoders =
        {
            // NVIDIA: constant quality, capped like libx264. CQ 24 matched CRF 20 in size and SSIM, a little sharper.
            new VideoEncoder("h264_nvenc", "placa de vídeo NVIDIA",
                "-preset", "p5", "-tune", "hq", "-rc", "vbr", "-cq", "24", "-b", "0", "-maxrate", "20M", "-bufsize", "30M"),
            // AMD: constant QP, the rate control every AMF driver has.
            new VideoEncoder("h264_amf", "placa de vídeo AMD",
                "-quality", "balanced", "-rc", "cqp", "-qp_i", "22", "-qp_p", "24", "-qp_b", "26"),
            // Intel Quick Sync: constant quality (ICQ).
            new VideoEncoder("h264_qsv", "placa de vídeo Intel",
                "-preset", "medium", "-global_quality", "23"),
        };
        // CRF 20 looks like the source; the rate cap keeps it within what TVs decode (High@4.1).
        static readonly VideoEncoder CpuEncoder = new VideoEncoder("libx264", "CPU",
            "-preset", "veryfast", "-crf", "20", "-maxrate", "20M", "-bufsize", "30M");
        // Text subtitles are rewritten as SRT (mov_text in .mp4); image ones are copied, and only fit in .mkv.
        static readonly HashSet<string> TextSubtitleCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "subrip", "srt", "ass", "ssa", "mov_text", "webvtt", "text" };
        static readonly HashSet<string> ImageSubtitleCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "hdmv_pgs_subtitle", "dvd_subtitle", "dvb_subtitle" };
        static readonly HashSet<string> PortugueseLanguages = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "por", "pt", "pob", "pt-br", "pt_br", "ptbr", "pt-pt" };
        static readonly Regex BrazilianTag = new Regex(@"bra[sz]il|pt[-_ ]?br|\bpob\b", RegexOptions.IgnoreCase);
        static readonly Regex EuropeanTag = new Regex(@"portugal|europe|pt[-_ ]?pt\b", RegexOptions.IgnoreCase);
        static readonly Regex ForcedTag = new Regex(@"forced|for[çc]ad", RegexOptions.IgnoreCase);
        static readonly Regex HearingImpairedTag = new Regex(@"\bsdh\b|\bcc\b|surdos", RegexOptions.IgnoreCase);
        static readonly Regex SeasonEpisode = new Regex(@"(?<![a-z])s(\d{1,2})[ ._-]*e(\d{1,3})(?!\d)", RegexOptions.IgnoreCase);
        static readonly Regex CrossEpisode = new Regex(@"(?<!\d)(\d{1,2})x(\d{2})(?!\d)", RegexOptions.IgnoreCase);
        static readonly Regex PortugueseTag = new Regex(@"(?:^|[ ._\-\[(])(?:pt[-_ ]?br|ptbr|pob|pt|por|portugu\w*|brazilian|brasil|brazil)(?:$|[ ._\-\])])", RegexOptions.IgnoreCase);
        static readonly Regex SampleTag = new Regex(@"(?:^|[ ._\-\[(])sample(?:$|[ ._\-\])])", RegexOptions.IgnoreCase);
        static readonly Regex Cue = new Regex(@"^[ \t]*\d+:\d{2}:\d{2}[,.]\d{1,3}[ \t]*-->[ \t]*(\d+):(\d{2}):(\d{2})[,.](\d{1,3})", RegexOptions.Multiline);
        static readonly Encoding Utf8 = new UTF8Encoding(false);
        static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

        readonly string ffmpeg;
        readonly string ffprobe;
        readonly Options options;
        readonly IReporter reporter;
        readonly object processLock = new object();
        Process running;
        volatile bool cancelled;
        // The detected encoder, set on the first video this run converts; the CPU after a card fails.
        VideoEncoder encoder;
        static readonly object DetectLock = new object();
        static VideoEncoder detected;

        public Processor(string ffmpeg, string ffprobe, Options options, IReporter reporter)
        {
            this.ffmpeg = ffmpeg;
            this.ffprobe = ffprobe;
            this.options = options;
            this.reporter = reporter;
        }

        // Next to LegendaTV.exe first, then on PATH.
        public static string FindTool(string name)
        {
            string file = name + ".exe";
            string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, file);
            if (File.Exists(local)) return local;
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in path.Split(Path.PathSeparator))
            {
                try
                {
                    string candidate = Path.Combine(dir.Trim().Trim('"'), file);
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException)
                {
                    // Malformed PATH entry.
                }
            }
            return null;
        }

        public void Cancel()
        {
            cancelled = true;
            lock (processLock)
            {
                if (running == null) return;
                try
                {
                    running.Kill();
                }
                catch (InvalidOperationException)
                {
                    // Already exited.
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // Exiting right now.
                }
            }
        }

        public Summary Run(string root)
        {
            var summary = new Summary();
            reporter.Log("Procurando vídeos em " + root);
            List<Job> jobs = FindJobs(root, summary);
            reporter.Log(string.Format("{0} vídeo(s) para processar.", jobs.Count));

            // null: failed, or not reached.
            var outcomes = new Result?[jobs.Count];
            for (int i = 0; i < jobs.Count && !cancelled; i++)
            {
                try
                {
                    Result result = ProcessOne(jobs[i], i, jobs.Count, root);
                    if (result != Result.Cancelled) outcomes[i] = result;
                    switch (result)
                    {
                        case Result.Done: summary.Done++; break;
                        case Result.AlreadyReady: summary.AlreadyReady++; break;
                        case Result.Missing: summary.Missing++; break;
                    }
                }
                catch (Exception ex)
                {
                    if (cancelled) break;
                    summary.Failed++;
                    LogHeader(jobs[i], root);
                    reporter.Log("  ✖ " + (ex is FileProblem ? ex.Message : "erro: " + ex.Message));
                }
            }
            if (options.RemoveSubtitles) RemoveSubtitles(jobs, outcomes, root);

            summary.Cancelled = cancelled;
            reporter.Log("");
            reporter.Log(cancelled ? "Cancelado. O arquivo em andamento ficou como estava." : "Concluído.");
            reporter.Log(string.Format("Prontos agora: {0} · Já estavam prontos: {1} · Sem legenda: {2} · Com problema: {3}",
                summary.Done, summary.AlreadyReady, summary.Missing, summary.Failed));
            return summary;
        }

        // An .srt goes once a video now carries it, checked, and no other video that uses it
        // (the same episode in another file) still needs it: each of them is done or already ready.
        // A video already ready is not enough alone, since its subtitle may not have come from this .srt.
        void RemoveSubtitles(List<Job> jobs, Result?[] outcomes, string root)
        {
            var bySubtitle = Enumerable.Range(0, jobs.Count)
                .Where(i => jobs[i].Subtitle != null)
                .GroupBy(i => jobs[i].Subtitle, StringComparer.OrdinalIgnoreCase);
            bool header = false;
            foreach (var group in bySubtitle)
            {
                bool embedded = group.Any(i => outcomes[i] == Result.Done);
                bool needed = group.Any(i => outcomes[i] != Result.Done && outcomes[i] != Result.AlreadyReady);
                if (!embedded || needed) continue;
                if (!header)
                {
                    reporter.Log("");
                    reporter.Log("Removendo os .srt que já estão nos vídeos:");
                    header = true;
                }
                string subtitle = group.Key;
                reporter.Log(Native.Recycle(subtitle)
                    ? "  " + Relative(root, subtitle)
                    : "  ⚠ não consegui remover " + Relative(root, subtitle) + " (está aberto em algum programa?)");
            }
        }

        List<Job> FindJobs(string root, Summary summary)
        {
            var jobs = new List<Job>();
            foreach (string dir in Directories(root))
            {
                if (cancelled) break;
                string[] files;
                try
                {
                    files = Directory.GetFiles(dir);
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }
                List<string> videos = files.Where(IsVideo).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                if (videos.Count == 0) continue;
                List<string> subtitles = files.Where(f => Path.GetExtension(f).Equals(".srt", StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (string video in videos)
                {
                    string reason;
                    bool ambiguous;
                    string subtitle = MatchSubtitle(video, videos, subtitles, out reason, out ambiguous);
                    // With several candidate .srt files the choice is the user's; the embedded subtitle
                    // is only the fallback when there is no .srt for the video at all.
                    if (ambiguous)
                    {
                        summary.Missing++;
                        reporter.Log("• " + Relative(root, video) + ": " + reason + ", ignorado");
                    }
                    else
                    {
                        jobs.Add(new Job { Video = video, Subtitle = subtitle, NoSubtitleReason = reason });
                    }
                }
            }
            return jobs;
        }

        // Skips hidden/system folders ($RECYCLE.BIN, System Volume Information) and junctions.
        static IEnumerable<string> Directories(string root)
        {
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                string dir = pending.Pop();
                yield return dir;
                string[] children;
                try
                {
                    children = Directory.GetDirectories(dir);
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }
                foreach (string child in children.OrderByDescending(c => c, StringComparer.OrdinalIgnoreCase))
                {
                    FileAttributes attributes;
                    try
                    {
                        attributes = File.GetAttributes(child);
                    }
                    catch (IOException)
                    {
                        continue;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        continue;
                    }
                    if ((attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0) continue;
                    pending.Push(child);
                }
            }
        }

        static bool IsVideo(string file)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            return VideoExtensions.Contains(Path.GetExtension(file).ToLowerInvariant())
                && name.IndexOf(TempMarker, StringComparison.OrdinalIgnoreCase) < 0
                && !SampleTag.IsMatch(name);
        }

        // In order: video.pt-BR.srt (or another Portuguese tag), video.srt, the same episode
        // code (S01E02 / 1x02), and finally the only .srt of a folder with a single video.
        // ambiguous: several .srt files fit and none is clearly the one.
        static string MatchSubtitle(string video, List<string> videos, List<string> subtitles, out string reason, out bool ambiguous)
        {
            reason = null;
            ambiguous = false;
            if (subtitles.Count == 0)
            {
                reason = "nenhum .srt na pasta";
                return null;
            }

            string name = Path.GetFileNameWithoutExtension(video);
            List<string> tagged = subtitles.Where(s =>
            {
                string n = Path.GetFileNameWithoutExtension(s);
                return n.Length > name.Length
                    && n.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)
                    && PortugueseTag.IsMatch(n.Substring(name.Length));
            }).ToList();
            if (tagged.Count == 1) return tagged[0];

            string exact = subtitles.FirstOrDefault(s => Path.GetFileNameWithoutExtension(s).Equals(name, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
            if (tagged.Count > 1)
            {
                reason = "mais de um .srt em português com o nome do vídeo";
                ambiguous = true;
                return null;
            }

            string episode = EpisodeKey(name);
            if (episode != null)
            {
                List<string> same = subtitles.Where(s => EpisodeKey(Path.GetFileNameWithoutExtension(s)) == episode).ToList();
                if (same.Count == 1) return same[0];
                if (same.Count > 1)
                {
                    List<string> portuguese = same.Where(s => PortugueseTag.IsMatch(Path.GetFileNameWithoutExtension(s))).ToList();
                    if (portuguese.Count == 1) return portuguese[0];
                    reason = "mais de um .srt para o mesmo episódio";
                    ambiguous = true;
                    return null;
                }
            }

            if (videos.Count == 1 && subtitles.Count == 1)
            {
                string other = EpisodeKey(Path.GetFileNameWithoutExtension(subtitles[0]));
                if (episode == null || other == null || other == episode) return subtitles[0];
            }
            reason = "nenhum .srt com o mesmo nome ou episódio";
            return null;
        }

        static string EpisodeKey(string name)
        {
            Match m = SeasonEpisode.Match(name);
            if (!m.Success) m = CrossEpisode.Match(name);
            if (!m.Success) return null;
            return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + "x"
                + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        }

        Result ProcessOne(Job job, int index, int count, string root)
        {
            string video = job.Video;
            string name = Path.GetFileName(video);
            string ext = Path.GetExtension(video).ToLowerInvariant();
            string outExt = options.ForceMkv || ext == ".avi" ? ".mkv" : ext;
            string final = Path.ChangeExtension(video, outExt);
            bool sameFile = string.Equals(final, video, StringComparison.OrdinalIgnoreCase);
            string temp = Path.Combine(Path.GetDirectoryName(video), Path.GetFileNameWithoutExtension(video) + TempMarker + outExt);

            reporter.Progress(index, count, name, "Analisando", 0);
            MediaInfo source;
            StreamInfo embedded = null;
            if (job.Subtitle != null)
            {
                LogHeader(job, root);
                reporter.Log("  legenda: " + Path.GetFileName(job.Subtitle));
                source = Probe(video);
            }
            else
            {
                source = Probe(video);
                string why;
                embedded = ChoosePortuguese(source, out why);
                if (embedded == null)
                {
                    reporter.Log("• " + Relative(root, video) + ": " + job.NoSubtitleReason + " e " + why + ", ignorado");
                    return Result.Missing;
                }
                LogHeader(job, root);
                reporter.Log("  sem .srt: fica a legenda em português do vídeo (" + Describe(embedded) + ")");
            }
            if (source.Of("video").Count == 0) throw new FileProblem("não encontrei imagem neste arquivo");
            bool image = embedded != null && !TextSubtitleCodecs.Contains(embedded.Codec);
            if (image && outExt != ".mkv")
                throw new FileProblem("essa legenda é imagem e só cabe em .mkv; ligue \"Salvar como .mkv\"");
            if (sameFile && IsReady(source, video, job.Subtitle, outExt))
            {
                reporter.Log("  ✔ já estava pronto");
                WarnIfVideoMayNotPlay(source);
                WarnIfAudioMayNotPlay(source);
                WarnIfTooBigForFat32(video);
                return Result.AlreadyReady;
            }
            if (!sameFile && File.Exists(final))
                throw new FileProblem("já existe " + Path.GetFileName(final) + "; apague ou renomeie um dos dois");

            bool convertVideo = options.ConvertVideo && source.Of("video").Any(v => !TvPlaysVideo(v));
            long size = new FileInfo(video).Length;
            long needed = (convertVideo ? size / ConvertedSizeDivisor * ConvertedSizeFactor : size) + SpaceMargin;
            long free = FreeSpace(video);
            if (free >= 0 && free < needed)
                throw new FileProblem("falta espaço no disco: precisa de uns " + FormatSize(needed) + " livres");

            string work = Path.Combine(Path.GetTempPath(), "legendatv-" + Guid.NewGuid().ToString("N"));
            string srt = null;
            string check = work + ".check.srt";
            bool keepTemp = false;
            try
            {
                // What the new file must carry: the number of cues (text) or of packets (image).
                long expected;
                double lastCue = 0;
                double writeFrom = 0;
                if (embedded == null)
                {
                    string encoding;
                    string text = ReadSubtitle(job.Subtitle, out encoding);
                    MatchCollection cues = Cue.Matches(text);
                    if (cues.Count == 0) throw new FileProblem("o .srt não tem nenhuma fala reconhecível");
                    lastCue = cues.Cast<Match>().Max(m => CueEnd(m));
                    reporter.Log(string.Format("  {0} falas, texto em {1}", cues.Count, encoding));

                    // ffmpeg gets the subtitle already converted to UTF-8, whatever the original encoding.
                    srt = work + ".srt";
                    File.WriteAllText(srt, text, Utf8);
                    string parsed = ExtractSubtitle(srt, "0:s:0", check, 0, null);
                    if (cancelled) return Result.Cancelled;
                    if (parsed == null) throw new FileProblem("o ffmpeg não conseguiu ler o .srt");
                    expected = Cue.Matches(parsed).Count;
                }
                else if (!image)
                {
                    string parsed = ExtractSubtitle(video, "0:" + embedded.Index.ToString(CultureInfo.InvariantCulture), check,
                        source.Duration, Stage(index, count, name, "Lendo a legenda", 0, ReadShare));
                    if (cancelled) return Result.Cancelled;
                    if (parsed == null) throw new FileProblem("o ffmpeg não conseguiu ler a legenda do vídeo");
                    MatchCollection cues = Cue.Matches(parsed);
                    if (cues.Count == 0) throw new FileProblem("a legenda em português do vídeo não tem nenhuma fala");
                    lastCue = cues.Cast<Match>().Max(m => CueEnd(m));
                    expected = cues.Count;
                    reporter.Log(string.Format("  {0} falas", cues.Count));
                    writeFrom = ReadShare;
                }
                else
                {
                    reporter.Progress(index, count, name, "Lendo a legenda", 0);
                    expected = CountPackets(video, embedded.Index.ToString(CultureInfo.InvariantCulture));
                    if (cancelled) return Result.Cancelled;
                    if (expected <= 0) throw new FileProblem("não consegui ler a legenda em imagem do vídeo, ou ela está vazia");
                    reporter.Log("  legenda em imagem: vai como está, sem conversão");
                    writeFrom = ReadShare;
                }

                TryDelete(temp); // leftover from an interrupted run
                var notes = new List<string>();
                var errors = new List<string>();
                double writeTo = convertVideo ? ConvertShare : WriteShare;
                VideoEncoder encoder = null;
                if (convertVideo)
                {
                    reporter.Progress(index, count, name, "Vendo se a placa de vídeo converte", writeFrom);
                    if (this.encoder == null) this.encoder = DetectEncoder(ffmpeg);
                    encoder = this.encoder;
                    if (cancelled) return Result.Cancelled;
                    reporter.Log("  convertendo o vídeo pela " + encoder.Label + " (" + encoder.Codec + ")");
                }
                else if (options.ConvertVideo)
                {
                    reporter.Log("  vídeo " + DescribeVideo(source.Of("video")[0]) + ": a TV já toca, vai sem converter");
                }
                int code = RunFfmpeg(BuildArgs(video, ext, srt, embedded, source, outExt, temp, encoder, notes), source.Duration,
                    Stage(index, count, name, encoder != null ? "Convertendo pela " + encoder.Label : "Gravando", writeFrom, writeTo), errors);
                if (cancelled) return Result.Cancelled;
                if (code != 0 && encoder != null && encoder != CpuEncoder)
                {
                    // A card can pass the test clip and still refuse a real video (size, a session limit):
                    // this video and the rest of the run go to the CPU.
                    reporter.Log("  ⚠ a conversão pela " + encoder.Label + " falhou (" + LastLines(errors, code) + "); convertendo pela CPU");
                    this.encoder = encoder = CpuEncoder;
                    notes.Clear();
                    errors.Clear();
                    TryDelete(temp);
                    code = RunFfmpeg(BuildArgs(video, ext, srt, embedded, source, outExt, temp, encoder, notes), source.Duration,
                        Stage(index, count, name, "Convertendo pela CPU", writeFrom, writeTo), errors);
                    if (cancelled) return Result.Cancelled;
                }
                if (code != 0) throw new FileProblem("o ffmpeg falhou: " + LastLines(errors, code));

                string problem = Verify(source, temp, outExt == ".mkv" && ext == ".mkv", convertVideo, image, expected, lastCue, check,
                    Stage(index, count, name, "Conferindo", writeTo, 1));
                if (cancelled) return Result.Cancelled;
                if (problem != null) throw new FileProblem("a conferência falhou (" + problem + "); o original não foi alterado");

                if (sameFile)
                {
                    try
                    {
                        File.Delete(video);
                    }
                    catch (IOException)
                    {
                        throw new FileProblem("não consegui substituir o arquivo; ele está aberto em algum programa?");
                    }
                    catch (UnauthorizedAccessException)
                    {
                        throw new FileProblem("não consegui substituir o arquivo; ele está aberto ou é somente leitura?");
                    }
                    // From here the temporary file is the only copy, so it must survive any failure.
                    keepTemp = true;
                    try
                    {
                        File.Move(temp, final);
                    }
                    catch (Exception ex)
                    {
                        throw new FileProblem("o arquivo novo ficou em " + temp + " e precisa ser renomeado (" + ex.Message + ")");
                    }
                    keepTemp = false;
                }
                else
                {
                    File.Move(temp, final);
                    try
                    {
                        File.Delete(video);
                    }
                    catch (IOException)
                    {
                        reporter.Log("  ⚠ não consegui apagar o original " + name + " (está aberto em algum programa?)");
                    }
                    catch (UnauthorizedAccessException)
                    {
                        reporter.Log("  ⚠ não consegui apagar o original " + name + " (está aberto ou é somente leitura?)");
                    }
                    reporter.Log("  agora é " + Path.GetFileName(final));
                }

                int removed = source.Of("subtitle").Count - (embedded != null ? 1 : 0);
                if (removed > 0) reporter.Log(string.Format("  legendas removidas: {0}", removed));
                foreach (string note in notes) reporter.Log("  " + note);
                reporter.Log("  ✔ pronto (" + FormatSize(new FileInfo(final).Length) + ")");
                WarnIfVideoMayNotPlay(source);
                WarnIfAudioMayNotPlay(source);
                WarnIfTooBigForFat32(final);
                return Result.Done;
            }
            finally
            {
                if (!keepTemp) TryDelete(temp);
                TryDelete(srt);
                TryDelete(check);
            }
        }

        // Already has exactly one subtitle, in Portuguese. With an .srt, the video must be newer than it;
        // without one, the track must also be on by default and in a format the TV reads.
        bool IsReady(MediaInfo info, string video, string subtitle, string outExt)
        {
            List<StreamInfo> subtitles = info.Of("subtitle");
            if (subtitles.Count != 1 || subtitles[0].Language != "por") return false;
            if (options.ConvertAudio && info.Of("audio").Any(a => !TvPlaysAudio(a))) return false;
            if (options.ConvertVideo && info.Of("video").Any(v => !TvPlaysVideo(v))) return false;
            if (subtitle != null) return File.GetLastWriteTimeUtc(subtitle) <= File.GetLastWriteTimeUtc(video);
            StreamInfo only = subtitles[0];
            string text = outExt == ".mkv" ? "subrip" : "mov_text";
            return only.Default && !only.Forced && (only.Codec == text || ImageSubtitleCodecs.Contains(only.Codec));
        }

        // The Portuguese (Brazil) subtitle to keep when there is no .srt. Forced tracks, tracks from
        // Portugal and formats that cannot be kept are out; then Brazilian-labelled first, text before
        // image, without SDH before with it, the default track first. reason says why there is none.
        static StreamInfo ChoosePortuguese(MediaInfo info, out string reason)
        {
            List<StreamInfo> subtitles = info.Of("subtitle");
            List<StreamInfo> portuguese = subtitles.Where(IsPortuguese).ToList();
            List<StreamInfo> brazilian = portuguese.Where(s => !EuropeanTag.IsMatch(s.Language + " " + s.Title)).ToList();
            List<StreamInfo> full = brazilian.Where(s => !s.Forced && !ForcedTag.IsMatch(s.Title)).ToList();
            List<StreamInfo> usable = full.Where(s => TextSubtitleCodecs.Contains(s.Codec) || ImageSubtitleCodecs.Contains(s.Codec)).ToList();
            reason = subtitles.Count == 0 ? "o vídeo não tem legenda embutida"
                : portuguese.Count == 0 ? "o vídeo não tem legenda em português"
                : brazilian.Count == 0 ? "a legenda em português do vídeo é de Portugal"
                : full.Count == 0 ? "o vídeo só tem a legenda forçada em português"
                : usable.Count == 0 ? "a legenda em português do vídeo está num formato que não sei manter (" + full[0].Codec + ")"
                : null;
            return usable
                .OrderByDescending(s => BrazilianTag.IsMatch(s.Language + " " + s.Title))
                .ThenByDescending(s => TextSubtitleCodecs.Contains(s.Codec))
                .ThenBy(s => s.HearingImpaired || HearingImpairedTag.IsMatch(s.Title))
                .ThenByDescending(s => s.Default)
                .ThenBy(s => s.Index)
                .FirstOrDefault();
        }

        static bool TvPlaysAudio(StreamInfo a)
        {
            return TvAudioCodecs.Contains(a.Codec) && a.Channels <= 2 && a.SampleRate <= 48000;
        }

        // For the log: "eac3 5.1", "aac estéreo".
        static string DescribeAudio(StreamInfo a)
        {
            string layout = a.Channels == 1 ? "mono" : a.Channels == 2 ? "estéreo" : a.Channels == 6 ? "5.1" : a.Channels == 8 ? "7.1"
                : a.Channels.ToString(CultureInfo.InvariantCulture) + " canais";
            return a.Channels > 0 ? a.Codec + " " + layout : a.Codec;
        }

        static bool TvPlaysVideo(StreamInfo v)
        {
            return TvVideoCodecs.Contains(v.Codec) && TvPixelFormats.Contains(v.PixelFormat)
                && v.Width <= 1920 && v.Height <= 1080 && !HdrTransfers.Contains(v.Transfer);
        }

        // For the log: "hevc 10-bit", "hevc 10-bit 3840x2160 HDR".
        static string DescribeVideo(StreamInfo v)
        {
            var parts = new List<string> { v.Codec };
            if (v.PixelFormat.Contains("p10")) parts.Add("10-bit");
            else if (v.PixelFormat.Contains("p12")) parts.Add("12-bit");
            if (v.Width > 1920 || v.Height > 1080)
                parts.Add(v.Width.ToString(CultureInfo.InvariantCulture) + "x" + v.Height.ToString(CultureInfo.InvariantCulture));
            if (HdrTransfers.Contains(v.Transfer)) parts.Add("HDR");
            return string.Join(" ", parts);
        }

        void WarnIfVideoMayNotPlay(MediaInfo info)
        {
            if (options.ConvertVideo) return;
            StreamInfo video = info.Of("video").FirstOrDefault(v => !TvPlaysVideo(v));
            if (video != null)
                reporter.Log("  ⚠ vídeo " + DescribeVideo(video) + ": se a TV tocar o som com a tela preta, ligue \"Converter o vídeo para H.264\" e processe de novo");
        }

        void WarnIfAudioMayNotPlay(MediaInfo info)
        {
            if (options.ConvertAudio) return;
            StreamInfo audio = info.Of("audio").FirstOrDefault(a => !TvPlaysAudio(a));
            if (audio != null)
                reporter.Log("  ⚠ áudio " + DescribeAudio(audio) + ": se a TV ficar sem som, ligue \"Converter o áudio para AAC estéreo\" e processe de novo");
        }

        // By the language tag; an untagged track counts when its title says Portuguese.
        static bool IsPortuguese(StreamInfo s)
        {
            if (PortugueseLanguages.Contains(s.Language)) return true;
            return (s.Language.Length == 0 || s.Language == "und") && PortugueseTag.IsMatch(s.Title);
        }

        // For the log: "faixa 3, subrip, "Português (Brasil)"".
        static string Describe(StreamInfo s)
        {
            string text = "faixa " + s.Index.ToString(CultureInfo.InvariantCulture) + ", " + s.Codec;
            return s.Title.Length > 0 ? text + ", \"" + s.Title + "\"" : text;
        }

        void LogHeader(Job job, string root)
        {
            if (job.HeaderLogged) return;
            job.HeaderLogged = true;
            reporter.Log("");
            reporter.Log("▶ " + Relative(root, job.Video));
        }

        // Progress for one stage, mapped onto [from, to] of the video's progress.
        Action<double> Stage(int index, int count, string file, string stage, double from, double to)
        {
            reporter.Progress(index, count, file, stage, from);
            return f => reporter.Progress(index, count, file, stage, from + f * (to - from));
        }

        // srt is an .srt to add; without it, embedded is the video's own subtitle to keep.
        // encoder converts the video the TV may not play; null when the video is copied as is.
        List<string> BuildArgs(string video, string ext, string srt, StreamInfo embedded, MediaInfo source, string outExt, string temp,
            VideoEncoder encoder, List<string> notes)
        {
            var args = new List<string>();
            if (ext == ".avi") args.AddRange(new[] { "-fflags", "+genpts" });
            args.AddRange(new[] { "-i", video });
            if (srt != null) args.AddRange(new[] { "-i", srt });
            args.AddRange(new[] { "-map", "0:V", "-map", "0:a?" });
            if (outExt == ".mkv") args.AddRange(new[] { "-map", "0:t?" });
            string subtitle = srt != null ? "1:0" : "0:" + embedded.Index.ToString(CultureInfo.InvariantCulture);
            args.AddRange(new[] { "-map", subtitle, "-c", "copy" });

            List<StreamInfo> videos = source.Of("video");
            if (encoder != null)
            {
                for (int i = 0; i < videos.Count; i++)
                {
                    if (TvPlaysVideo(videos[i])) continue;
                    string n = i.ToString(CultureInfo.InvariantCulture);
                    bool hdr = HdrTransfers.Contains(videos[i].Transfer);
                    var filters = new List<string>();
                    // Fitting to 1080p first leaves the tone mapping, the slowest step, a quarter of a 4K picture.
                    if (videos[i].Width > 1920 || videos[i].Height > 1080) filters.Add(FitFullHdFilter);
                    if (hdr) filters.Add(ToneMapFilter);
                    filters.Add("format=yuv420p");
                    args.AddRange(new[] { "-filter:v:" + n, string.Join(",", filters) });
                    args.AddRange(encoder.Args(n));
                    if (hdr) args.AddRange(new[] { "-color_primaries:v:" + n, "bt709", "-color_trc:v:" + n, "bt709", "-colorspace:v:" + n, "bt709" });
                    notes.Add(string.Format("vídeo {0}: {1} → h264, pela {2}", i + 1, DescribeVideo(videos[i]), encoder.Label));
                }
            }

            List<StreamInfo> audio = source.Of("audio");
            if (options.ConvertAudio)
            {
                for (int i = 0; i < audio.Count; i++)
                {
                    if (TvPlaysAudio(audio[i])) continue;
                    string n = i.ToString(CultureInfo.InvariantCulture);
                    // 5.1 and 7.1 are mixed down to two channels; AAC above 48 kHz is rare on TVs.
                    args.AddRange(new[] { "-c:a:" + n, "aac", "-b:a:" + n, "192k", "-ac:a:" + n, "2" });
                    if (audio[i].SampleRate > 48000) args.AddRange(new[] { "-ar:a:" + n, "48000" });
                    notes.Add(string.Format("áudio {0}: {1} → aac estéreo", i + 1, DescribeAudio(audio[i])));
                }
            }

            bool text = srt != null || TextSubtitleCodecs.Contains(embedded.Codec);
            args.AddRange(new[]
            {
                "-c:s", !text ? "copy" : outExt == ".mkv" ? "srt" : "mov_text",
                "-metadata:s:s:0", "language=por",
                "-metadata:s:s:0", "title=" + SubtitleTitle,
                "-disposition:s:0", "default",
            });
            // Some TVs skip a track that is not flagged default, so make sure each kind has one.
            if (!videos.Any(s => s.Default)) args.AddRange(new[] { "-disposition:v:0", "default" });
            if (audio.Count > 0 && !audio.Any(s => s.Default)) args.AddRange(new[] { "-disposition:a:0", "default" });
            if (outExt != ".mkv") args.AddRange(new[] { "-movflags", "+faststart" });
            args.Add(temp);
            return args;
        }

        // expected: cues of the subtitle as ffmpeg reads it, or packets for an image subtitle.
        string Verify(MediaInfo source, string temp, bool keepsAttachments, bool convertedVideo, bool image, long expected, double lastCue,
            string check, Action<double> progress)
        {
            MediaInfo output = Probe(temp);
            if (output.Of("video").Count != source.Of("video").Count) return "faltou vídeo";
            if (convertedVideo && !output.Of("video").All(TvPlaysVideo)) return "o vídeo convertido não ficou em H.264 até 1080p";
            if (output.Of("audio").Count != source.Of("audio").Count) return "faltou áudio";
            if (options.ConvertAudio && !output.Of("audio").All(TvPlaysAudio)) return "o áudio convertido não ficou em AAC estéreo";
            if (keepsAttachments && output.Of("attachment").Count != source.Of("attachment").Count) return "faltou anexo";
            List<StreamInfo> subtitles = output.Of("subtitle");
            if (subtitles.Count != 1 || subtitles[0].Language != "por") return "a legenda nova não é a única";
            if (source.Duration > 0
                && (output.Duration < source.Duration - 2 || output.Duration > Math.Max(source.Duration, lastCue) + 2))
                return "a duração mudou";

            if (image)
            {
                long packets = CountPackets(temp, "s:0");
                if (packets < 0) return cancelled ? null : "não consegui ler a legenda gravada";
                return packets == expected ? null : string.Format("{0} de {1} pacotes da legenda", packets, expected);
            }
            string embedded = ExtractSubtitle(temp, "0:s:0", check, output.Duration, progress);
            if (embedded == null) return cancelled ? null : "não consegui ler a legenda gravada";
            int got = Cue.Matches(embedded).Count;
            if (got != expected) return string.Format("{0} de {1} falas", got, expected);
            if (embedded.IndexOf('�') >= 0) return "acentos corrompidos";
            return null;
        }

        // The first hardware encoder that turns a second of test picture into H.264, with the settings
        // it will use; libx264 when none does (no such card, or an old driver). Found once per program
        // run, so the window can show it before anything is processed.
        public static VideoEncoder DetectEncoder(string ffmpeg)
        {
            lock (DetectLock)
            {
                if (detected != null) return detected;
                foreach (VideoEncoder candidate in HardwareEncoders)
                {
                    if (EncodesTestClip(ffmpeg, candidate)) return detected = candidate;
                }
                return detected = CpuEncoder;
            }
        }

        static bool EncodesTestClip(string ffmpeg, VideoEncoder candidate)
        {
            var args = new List<string> { "-nostdin", "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc2=s=1280x720:r=24:d=1", "-vf", "format=yuv420p" };
            args.AddRange(candidate.Args("0"));
            args.AddRange(new[] { "-f", "null", "-" });
            var info = new ProcessStartInfo(ffmpeg, string.Join(" ", args.Select(Quote)))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            try
            {
                using (var process = new Process { StartInfo = info })
                {
                    process.OutputDataReceived += (s, e) => { };
                    process.ErrorDataReceived += (s, e) => { };
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    // A second of 720p takes well under this; a hung driver must not hold the program.
                    if (!process.WaitForExit(30000))
                    {
                        try
                        {
                            process.Kill();
                        }
                        catch (InvalidOperationException)
                        {
                            // Exited meanwhile.
                        }
                        return false;
                    }
                    return process.ExitCode == 0;
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return false;
            }
        }

        // One subtitle stream of input (map, e.g. 0:s:0) as SRT text, as ffmpeg sees it; null if ffmpeg fails.
        string ExtractSubtitle(string input, string map, string check, double duration, Action<double> progress)
        {
            var errors = new List<string>();
            int code = RunFfmpeg(new List<string> { "-i", input, "-map", map, "-f", "srt", check }, duration, progress, errors);
            if (code != 0 || !File.Exists(check)) return null;
            return File.ReadAllText(check, Encoding.UTF8);
        }

        // Packets of one stream (an ffprobe stream specifier), reading the whole file; -1 if ffprobe fails.
        // Image subtitles cannot be compared as text, so their packets are counted instead.
        long CountPackets(string file, string stream)
        {
            long packets = -1;
            int code = RunProcess(ffprobe, new List<string>
            {
                "-v", "error", "-select_streams", stream, "-count_packets",
                "-show_entries", "stream=nb_read_packets", "-of", "csv=p=0", file,
            }, line =>
            {
                long n;
                if (long.TryParse(line.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) packets = n;
            }, line => { });
            return code == 0 ? packets : -1;
        }

        void WarnIfTooBigForFat32(string file)
        {
            if (new FileInfo(file).Length > Fat32Limit)
                reporter.Log("  ⚠ tem mais de 4 GB: não cabe em pendrive FAT32. Use um pendrive em exFAT ou NTFS, se a TV aceitar.");
        }

        MediaInfo Probe(string file)
        {
            var info = new MediaInfo();
            var errors = new List<string>();
            int code = RunProcess(ffprobe, new List<string>
            {
                "-v", "error",
                "-show_entries", "format=duration:stream=index,codec_type,codec_name,channels,sample_rate,pix_fmt,width,height,color_transfer"
                    + ":stream_tags=language,title"
                    + ":stream_disposition=default,forced,hearing_impaired,attached_pic",
                "-of", "compact=p=1:nk=0",
                file,
            }, line => ParseProbeLine(line, info), line => errors.Add(line));
            if (code != 0) throw new FileProblem("não consegui ler o vídeo: " + LastLines(errors, code));
            return info;
        }

        static void ParseProbeLine(string line, MediaInfo info)
        {
            string[] parts = SplitCompact(line);
            if (parts[0] == "format")
            {
                foreach (KeyValuePair<string, string> kv in Pairs(parts))
                {
                    double duration;
                    if (kv.Key == "duration" && double.TryParse(kv.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out duration))
                        info.Duration = duration;
                }
            }
            else if (parts[0] == "stream")
            {
                var stream = new StreamInfo();
                foreach (KeyValuePair<string, string> kv in Pairs(parts))
                {
                    switch (kv.Key)
                    {
                        case "index": int.TryParse(kv.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out stream.Index); break;
                        case "codec_type": stream.Type = kv.Value; break;
                        case "codec_name": stream.Codec = kv.Value; break;
                        case "channels": int.TryParse(kv.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out stream.Channels); break;
                        case "sample_rate": int.TryParse(kv.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out stream.SampleRate); break;
                        case "pix_fmt": stream.PixelFormat = kv.Value; break;
                        case "color_transfer": stream.Transfer = kv.Value; break;
                        case "width": int.TryParse(kv.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out stream.Width); break;
                        case "height": int.TryParse(kv.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out stream.Height); break;
                        case "tag:language": stream.Language = kv.Value.ToLowerInvariant(); break;
                        case "tag:title": stream.Title = kv.Value; break;
                        case "disposition:default": stream.Default = kv.Value == "1"; break;
                        case "disposition:forced": stream.Forced = kv.Value == "1"; break;
                        case "disposition:hearing_impaired": stream.HearingImpaired = kv.Value == "1"; break;
                        case "disposition:attached_pic": stream.AttachedPic = kv.Value == "1"; break;
                    }
                }
                info.Streams.Add(stream);
            }
        }

        // A line of ffprobe's compact output split on '|', undoing its C-style escapes
        // (a track title may contain '|' or '\').
        static string[] SplitCompact(string line)
        {
            var parts = new List<string>();
            var current = new StringBuilder();
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '\\' && i + 1 < line.Length)
                {
                    char next = line[++i];
                    current.Append(next == 'n' ? '\n' : next == 't' ? '\t' : next == 'r' ? '\r' : next);
                }
                else if (c == '|')
                {
                    parts.Add(current.ToString());
                    current.Clear();
                }
                else
                {
                    current.Append(c);
                }
            }
            parts.Add(current.ToString());
            return parts.ToArray();
        }

        static IEnumerable<KeyValuePair<string, string>> Pairs(string[] parts)
        {
            for (int i = 1; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                if (eq > 0) yield return new KeyValuePair<string, string>(parts[i].Substring(0, eq), parts[i].Substring(eq + 1));
            }
        }

        int RunFfmpeg(List<string> args, double duration, Action<double> progress, List<string> errors)
        {
            var all = new List<string> { "-nostdin", "-hide_banner", "-loglevel", "error", "-nostats", "-progress", "pipe:1", "-y" };
            all.AddRange(args);
            return RunProcess(ffmpeg, all, line =>
            {
                if (progress == null || duration <= 0) return;
                int eq = line.IndexOf('=');
                if (eq < 0) return;
                string key = line.Substring(0, eq);
                long micros;
                if ((key == "out_time_us" || key == "out_time_ms")
                    && long.TryParse(line.Substring(eq + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out micros))
                    progress(Math.Max(0, Math.Min(1, micros / 1e6 / duration)));
            }, line => errors.Add(line));
        }

        int RunProcess(string exe, List<string> args, Action<string> onOutput, Action<string> onError)
        {
            var info = new ProcessStartInfo(exe, string.Join(" ", args.Select(Quote)))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Utf8,
                StandardErrorEncoding = Utf8,
            };
            using (var process = new Process { StartInfo = info })
            {
                process.OutputDataReceived += (s, e) => { if (e.Data != null) onOutput(e.Data); };
                process.ErrorDataReceived += (s, e) => { if (e.Data != null) onError(e.Data); };
                lock (processLock)
                {
                    if (cancelled) return -1;
                    process.Start();
                    running = process;
                }
                try
                {
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    process.WaitForExit();
                }
                finally
                {
                    lock (processLock) running = null;
                }
                return process.ExitCode;
            }
        }

        // Windows command-line quoting (CommandLineToArgvW rules).
        static string Quote(string arg)
        {
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return arg;
            var sb = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }
                sb.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes);
                backslashes = 0;
                sb.Append(c);
            }
            sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        // UTF-8/UTF-16 by BOM, then strict UTF-8, else Windows-1252 (the usual for Brazilian .srt).
        static string ReadSubtitle(string path, out string encoding)
        {
            if (new FileInfo(path).Length > MaxSubtitleBytes) throw new FileProblem("o .srt é grande demais para ser uma legenda");
            byte[] raw = File.ReadAllBytes(path);
            if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
            {
                encoding = "UTF-8";
                return Encoding.UTF8.GetString(raw, 3, raw.Length - 3);
            }
            if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE)
            {
                encoding = "UTF-16";
                return Encoding.Unicode.GetString(raw, 2, raw.Length - 2);
            }
            if (raw.Length >= 2 && raw[0] == 0xFE && raw[1] == 0xFF)
            {
                encoding = "UTF-16";
                return Encoding.BigEndianUnicode.GetString(raw, 2, raw.Length - 2);
            }
            try
            {
                string text = new UTF8Encoding(false, true).GetString(raw);
                encoding = "UTF-8";
                return text;
            }
            catch (DecoderFallbackException)
            {
                encoding = "Windows-1252";
                return Encoding.GetEncoding(1252).GetString(raw);
            }
        }

        static double CueEnd(Match m)
        {
            string fraction = m.Groups[4].Value;
            return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 3600
                + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * 60
                + int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)
                + int.Parse(fraction, CultureInfo.InvariantCulture) / Math.Pow(10, fraction.Length);
        }

        static string LastLines(List<string> lines, int code)
        {
            List<string> useful = lines.Where(l => l.Trim().Length > 0).ToList();
            if (useful.Count == 0) return "código " + code;
            return string.Join(" | ", useful.Skip(Math.Max(0, useful.Count - 3)));
        }

        static long FreeSpace(string path)
        {
            try
            {
                return new DriveInfo(Path.GetPathRoot(path)).AvailableFreeSpace;
            }
            catch (ArgumentException)
            {
                return -1; // network path
            }
            catch (IOException)
            {
                return -1;
            }
            catch (UnauthorizedAccessException)
            {
                return -1;
            }
        }

        static string FormatSize(long bytes)
        {
            if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.0", PtBr) + " GB";
            return (bytes / (double)(1L << 20)).ToString("0", PtBr) + " MB";
        }

        static string Relative(string root, string path)
        {
            string prefix = root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? path.Substring(prefix.Length) : path;
        }

        static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException)
            {
                // Best effort: a leftover temp file is removed on the next run.
            }
            catch (UnauthorizedAccessException)
            {
                // Same as above.
            }
        }
    }
}
