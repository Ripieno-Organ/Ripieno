// Written for Ripieno (GPL-3.0-or-later). It follows the pipeline and the default values of RapidOCR
// (https://github.com/RapidAI/RapidOCR, Apache 2.0), which runs the PaddleOCR models (PaddlePaddle, Apache 2.0).

using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>A piece of text the OCR found, in the coordinates of the image it was given.</summary>
public readonly record struct OcrText(SKRectI Box, string Text, float Confidence);

/// <summary>One character of a line read by <see cref="PaddleOcr.RecognizeLine"/>: where its column sits (pixels from the line's left) and how sure the reading is.</summary>
public readonly record struct OcrChar(string Text, float X, float Confidence);

/// <summary>
/// PaddleOCR (PP-OCRv6 small, multilingual Latin, Apache 2.0) on ONNX Runtime CPU
/// (6 Nov 2026, user: the words of scanned hymns must come out right from the reading, Tesseract inside Audiveris slips
/// letters). Same pipeline as RapidOCR: detection DBNet, recognition CTC, no orientation classifier (printed hymn books
/// are upright). Ripieno uses it two ways: <see cref="RecognizeCrop"/> on a syllable whose place Audiveris already knows,
/// and <see cref="Read"/> on a whole lyric line to count the words Audiveris may have lost.
/// </summary>
public sealed class PaddleOcr : IDisposable
{
    public const string DetectionModelFileName = "PP-OCRv6_det_small.onnx";
    public const string RecognitionModelFileName = "PP-OCRv6_rec_small.onnx";

    // RapidOCR defaults, except the detection size limit (1600 measured as accurate and much faster).
    private const int MinSideLength = 30, MaxSideLength = 2000, DetectionLimit = 1600;
    private const int PaddingMinHeight = 30, PaddingWidthHeightRatio = 8;
    private const float BinaryThreshold = 0.3f, BoxThreshold = 0.5f, UnclipRatio = 1.6f, TextScoreThreshold = 0.5f;
    private const int MaxCandidates = 1000, MinBoxSize = 3, RecHeight = 48, RecMinWidth = 320, RecBatchSize = 6;

    /// <summary>The models ship in OCR\ beside the program (assets/OCR in the repository).</summary>
    public static string ModelsFolder => Path.Combine(AppContext.BaseDirectory, "OCR");

    public static bool IsAvailable => File.Exists(Path.Combine(ModelsFolder, DetectionModelFileName)) &&
        File.Exists(Path.Combine(ModelsFolder, RecognitionModelFileName)) && RuntimeFits;

    /// <summary>
    /// ONNX Runtime 1.2x is built with Visual Studio 2022 17.10+: with an older Microsoft C++ runtime in Windows
    /// (msvcp140.dll 14.31 on the office PC, 24 Nov 2026) its first call crashes the whole program with an access violation
    /// that no catch can stop. The DLL Windows would load (beside the program first, then System32) is checked before.
    /// </summary>
    public static bool RuntimeFits => s_runtimeFits.Value;

    private static readonly Lazy<bool> s_runtimeFits = new(() =>
    {
        if (!OperatingSystem.IsWindows()) return true;
        foreach (string folder in new[] { AppContext.BaseDirectory, Environment.SystemDirectory })
        {
            string dll = Path.Combine(folder, "msvcp140.dll");
            if (!File.Exists(dll)) continue;
            var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(dll);
            return v.FileMajorPart > 14 || (v.FileMajorPart == 14 && v.FileMinorPart >= 40);
        }
        return false;
    });

    private static readonly Lazy<PaddleOcr> SharedInstance = new(() => { UseOwnRuntime(); return new PaddleOcr(ModelsFolder); }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static int s_resolverSet;

    /// <summary>
    /// ONNX Runtime from Ripieno's own files, never Windows' (24 Nov 2026): a Windows update of 23 Nov put
    /// onnxruntime.dll 1.17 in System32, it was loaded instead of the 1.29 the managed side expects and the first call
    /// (GetCompileApi) crashed the whole program with an access violation. The library is resolved by full path from the
    /// folders .NET probes for this program's native files.
    /// </summary>
    private static void UseOwnRuntime()
    {
        if (!OperatingSystem.IsWindows() || Interlocked.Exchange(ref s_resolverSet, 1) == 1) return;
        OwnCppRuntime.Load();
        string? own = OwnRuntimePath();
        if (own == null) return;
        System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(typeof(SessionOptions).Assembly, (name, _, _) =>
            name.StartsWith("onnxruntime", StringComparison.OrdinalIgnoreCase) && !name.Contains("providers", StringComparison.OrdinalIgnoreCase)
                ? System.Runtime.InteropServices.NativeLibrary.Load(own) : IntPtr.Zero);
    }

    private static string? OwnRuntimePath()
    {
        var folders = new List<string>();
        if (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") is string dirs)
            folders.AddRange(dirs.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        folders.Add(AppContext.BaseDirectory);
        folders.Add(Path.Combine(AppContext.BaseDirectory, "runtimes", System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "win-arm64" : "win-x64", "native"));
        return folders.Select(f => Path.Combine(f, "onnxruntime.dll")).FirstOrDefault(p =>
            File.Exists(p) && !p.StartsWith(Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Loaded once (about a second) and kept: a page of hymn words is a few hundred recognitions.</summary>
    public static PaddleOcr Shared => SharedInstance.Value;

    private readonly InferenceSession _detector, _recognizer;
    private readonly string[] _characters;
    private readonly object _sync = new();

    public PaddleOcr(string modelsFolder)
    {
        using var options = new SessionOptions
        {
            // More threads spill onto efficiency cores and get slower; 8 was the measured optimum.
            IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8),
            InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
        };
        _detector = new InferenceSession(Path.Combine(modelsFolder, DetectionModelFileName), options);
        try
        {
            _recognizer = new InferenceSession(Path.Combine(modelsFolder, RecognitionModelFileName), options);
            // CTC classes: blank, the model's dictionary, then space.
            string[] dictionary = _recognizer.ModelMetadata.CustomMetadataMap["character"].Split('\n');
            _characters = ["", .. dictionary, " "];
        }
        catch
        {
            _detector.Dispose();
            throw;
        }
    }

    /// <summary>Every text box found in <paramref name="source"/>, top to bottom then left to right, in its pixels.</summary>
    public IReadOnlyList<OcrText> Read(SKBitmap source)
    {
        lock (_sync)
        {
            using SKBitmap image = Prepare(source, out float ratioX, out float ratioY, out int paddingTop);
            List<SKRectI> boxes = Detect(image);
            var found = new List<OcrText>();
            if (boxes.Count == 0) return found;
            var texts = RecognizeBoxes(image, boxes);
            for (int i = 0; i < boxes.Count; i++)
            {
                if (texts[i].Text.Length == 0) continue;
                SKRectI b = boxes[i];
                found.Add(new OcrText(new SKRectI((int)(b.Left * ratioX), (int)((b.Top - paddingTop) * ratioY),
                    (int)(b.Right * ratioX), (int)((b.Bottom - paddingTop) * ratioY)), texts[i].Text, texts[i].Confidence));
            }
            return found;
        }
    }

    /// <summary>
    /// The recogniser alone on an image that already is one line of text (a syllable cut where Audiveris placed it):
    /// no detection, so a short syllable is never dropped as too small. Empty text when it is unsure.
    /// </summary>
    public OcrText RecognizeCrop(SKBitmap crop)
    {
        lock (_sync)
        {
            using SKBitmap image = crop.ColorType == SKColorType.Bgra8888 ? crop.Copy() : crop.Copy(SKColorType.Bgra8888);
            var result = RecognizeBoxes(image, [new SKRectI(0, 0, image.Width, image.Height)], rotateTall: false)[0];
            return new OcrText(new SKRectI(0, 0, crop.Width, crop.Height), result.Text, result.Confidence);
        }
    }

    /// <summary>
    /// One line of text read with the place of every character (10 Nov 2026): the recogniser gives one answer per column
    /// of the line, so each character it prints is known to sit at that column. <paramref name="allowed"/> limits the
    /// alphabet (words under the notes hold no digits, no brackets): the best allowed character of a column wins, which
    /// is the reading of a «0» as «o» made by the recogniser itself instead of a table of slips.
    /// </summary>
    public IReadOnlyList<OcrChar> RecognizeLine(SKBitmap line, Func<string, bool>? allowed = null)
    {
        lock (_sync)
        {
            using SKBitmap image = line.ColorType == SKColorType.Bgra8888 ? line.Copy() : line.Copy(SKColorType.Bgra8888);
            int recWidth = Math.Max(RecMinWidth, (int)Math.Ceiling(RecHeight * (float)image.Width / image.Height));
            int resizedWidth = Math.Max(1, (int)Math.Ceiling(RecHeight * (float)image.Width / image.Height));
            var input = new DenseTensor<float>([1, 3, RecHeight, recWidth]);
            using (SKBitmap resized = Resize(image, resizedWidth, RecHeight)) FillTensor(input, 0, resized);
            using var results = _recognizer.Run([NamedOnnxValue.CreateFromTensor(_recognizer.InputMetadata.Keys.First(), input)]);
            Tensor<float> output = results.First().AsTensor<float>();
            int steps = output.Dimensions[1], classes = output.Dimensions[2];
            ReadOnlySpan<float> scores = ((DenseTensor<float>)output).Buffer.Span[..(steps * classes)];
            bool[]? ok = allowed == null ? null : _allowedCache.GetOrAdd(allowed, f => _characters.Select((c, i) => i == 0 || f(c)).ToArray());
            float columnWidth = (float)recWidth / steps * image.Height / RecHeight;   // in pixels of the line given
            var found = new List<OcrChar>();
            int previous = -1;
            for (int t = 0; t < steps; t++)
            {
                ReadOnlySpan<float> step = scores.Slice(t * classes, classes);
                int best = 0;
                float bestValue = step[0];
                for (int c = 1; c < step.Length && c < _characters.Length; c++)
                    if (step[c] > bestValue && (ok == null || ok[c])) { bestValue = step[c]; best = c; }
                if (best != 0 && best != previous) found.Add(new OcrChar(_characters[best], (t + 0.5f) * columnWidth, bestValue));
                previous = best;
            }
            return found;
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<Func<string, bool>, bool[]> _allowedCache = new();

    /// <summary>Every character the recogniser knows (to see what an alphabet can be made of).</summary>
    public IReadOnlyList<string> Characters => _characters;

    /// <summary>The whole image as lines of text, one line per box.</summary>
    public string Recognize(SKBitmap source, bool singleLine = false) => JoinLines(Read(source), singleLine);

    // Bounds the image size and adds black bands to very short or very wide images, as RapidOCR does.
    private static SKBitmap Prepare(SKBitmap source, out float ratioX, out float ratioY, out int paddingTop)
    {
        SKBitmap image = source.ColorType == SKColorType.Bgra8888 ? source.Copy() : source.Copy(SKColorType.Bgra8888);
        ratioX = ratioY = 1f;
        if (Math.Max(image.Width, image.Height) > MaxSideLength)
            image = ResizeRounded(image, (float)MaxSideLength / Math.Max(image.Width, image.Height), ref ratioX, ref ratioY);
        if (Math.Min(image.Width, image.Height) < MinSideLength)
            image = ResizeRounded(image, (float)MinSideLength / Math.Min(image.Width, image.Height), ref ratioX, ref ratioY);

        paddingTop = 0;
        int w = image.Width, h = image.Height;
        if (h <= PaddingMinHeight || (float)w / h > PaddingWidthHeightRatio)
        {
            int newHeight = Math.Max(w / PaddingWidthHeightRatio, PaddingMinHeight) * 2;
            paddingTop = Math.Abs(newHeight - h) / 2;
            var padded = new SKBitmap(new SKImageInfo(w, h + paddingTop * 2, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(padded))
            {
                canvas.Clear(SKColors.Black);
                canvas.DrawBitmap(image, 0, paddingTop);
            }
            image.Dispose();
            image = padded;
        }
        return image;
    }

    private static SKBitmap ResizeRounded(SKBitmap image, float ratio, ref float ratioX, ref float ratioY)
    {
        int w = RoundTo32((int)(image.Width * ratio)), h = RoundTo32((int)(image.Height * ratio));
        if (w <= 0 || h <= 0) return image;
        SKBitmap resized = Resize(image, w, h);
        ratioX = (float)image.Width / w;
        ratioY = (float)image.Height / h;
        image.Dispose();
        return resized;
    }

    private static int RoundTo32(int value) => (int)Math.Round(value / 32.0, MidpointRounding.ToEven) * 32;

    private static SKBitmap Resize(SKBitmap image, int width, int height) =>
        image.Resize(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));

    private List<SKRectI> Detect(SKBitmap image)
    {
        int w = image.Width, h = image.Height;
        float ratio = Math.Max(w, h) > DetectionLimit ? (float)DetectionLimit / Math.Max(w, h) : 1f;
        int dw = RoundTo32((int)(w * ratio)), dh = RoundTo32((int)(h * ratio));
        if (dw <= 0 || dh <= 0) return [];

        DenseTensor<float> input;
        using (SKBitmap resized = dw == w && dh == h ? image.Copy() : Resize(image, dw, dh))
            input = ToTensor(resized, dw);
        using var results = _detector.Run([NamedOnnxValue.CreateFromTensor(_detector.InputMetadata.Keys.First(), input)]);
        Tensor<float> output = results.First().AsTensor<float>();
        int mh = output.Dimensions[2], mw = output.Dimensions[3];
        float[] probability = ((DenseTensor<float>)output).Buffer.ToArray();

        // Binarize and dilate with the 2x2 kernel of the reference (offsets -1..0).
        bool[] mask = new bool[mh * mw];
        for (int y = 0; y < mh; y++)
            for (int x = 0; x < mw; x++)
                mask[y * mw + x] = probability[y * mw + x] > BinaryThreshold ||
                    (x > 0 && probability[y * mw + x - 1] > BinaryThreshold) ||
                    (y > 0 && probability[(y - 1) * mw + x] > BinaryThreshold) ||
                    (x > 0 && y > 0 && probability[(y - 1) * mw + x - 1] > BinaryThreshold);

        List<SKRectI> boxes = [];
        foreach (SKRectI c in ConnectedComponents(mask, mw, mh))
        {
            // Inclusive pixel bounds: the contour runs through pixel centres, so the rectangle is (right-left) wide.
            int cw = c.Right - c.Left, ch = c.Bottom - c.Top;
            if (Math.Min(cw, ch) < MinBoxSize) continue;
            if (MeanScore(probability, mw, c) < BoxThreshold) continue;
            float distance = cw * ch * UnclipRatio / (2f * (cw + ch));
            float left = c.Left - distance, top = c.Top - distance, right = c.Right + distance, bottom = c.Bottom + distance;
            if (Math.Min(right - left, bottom - top) < MinBoxSize + 2) continue;
            int x0 = Math.Clamp((int)Math.Round(left / mw * w), 0, w - 1), x1 = Math.Clamp((int)Math.Round(right / mw * w), 0, w - 1);
            int y0 = Math.Clamp((int)Math.Round(top / mh * h), 0, h - 1), y1 = Math.Clamp((int)Math.Round(bottom / mh * h), 0, h - 1);
            if (x1 - x0 <= 3 || y1 - y0 <= 3) continue;
            boxes.Add(new SKRectI(x0, y0, x1, y1));
        }

        // Top to bottom; boxes whose tops are within 10 px form a line, read left to right.
        boxes.Sort((a, b) => a.Top.CompareTo(b.Top));
        List<(int Line, SKRectI Box)> ordered = [];
        int line = 0;
        for (int i = 0; i < boxes.Count; i++)
        {
            if (i > 0 && boxes[i].Top - boxes[i - 1].Top >= 10) line++;
            ordered.Add((line, boxes[i]));
        }
        return ordered.OrderBy(x => x.Line).ThenBy(x => x.Box.Left).Select(x => x.Box).ToList();
    }

    private static List<SKRectI> ConnectedComponents(bool[] mask, int width, int height)
    {
        List<SKRectI> components = [];
        bool[] visited = new bool[mask.Length];
        var stack = new Stack<int>();
        for (int start = 0; start < mask.Length && components.Count < MaxCandidates; start++)
        {
            if (!mask[start] || visited[start]) continue;
            int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
            visited[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int p = stack.Pop(), px = p % width, py = p / width;
                left = Math.Min(left, px); right = Math.Max(right, px);
                top = Math.Min(top, py); bottom = Math.Max(bottom, py);
                for (int dy = -1; dy <= 1; dy++)
                {
                    int ny = py + dy;
                    if (ny < 0 || ny >= height) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = px + dx;
                        if (nx < 0 || nx >= width) continue;
                        int n = ny * width + nx;
                        if (mask[n] && !visited[n])
                        {
                            visited[n] = true;
                            stack.Push(n);
                        }
                    }
                }
            }
            components.Add(new SKRectI(left, top, right, bottom));
        }
        return components;
    }

    private static float MeanScore(float[] probability, int width, SKRectI box)
    {
        double sum = 0;
        for (int y = box.Top; y <= box.Bottom; y++)
            for (int x = box.Left; x <= box.Right; x++)
                sum += probability[y * width + x];
        return (float)(sum / ((box.Right - box.Left + 1) * (box.Bottom - box.Top + 1)));
    }

    private (string Text, float Confidence)[] RecognizeBoxes(SKBitmap image, List<SKRectI> boxes, bool rotateTall = true)
    {
        SKBitmap[] crops = boxes.Select(b => Crop(image, b, rotateTall)).ToArray();
        try
        {
            var texts = new (string, float)[crops.Length];
            // Similar aspect ratios share a batch, so little padding is wasted.
            int[] order = Enumerable.Range(0, crops.Length).OrderBy(i => (float)crops[i].Width / crops[i].Height).ToArray();
            for (int start = 0; start < order.Length; start += RecBatchSize)
            {
                int[] batch = order.Skip(start).Take(RecBatchSize).ToArray();
                float maxRatio = Math.Max((float)RecMinWidth / RecHeight, batch.Max(i => (float)crops[i].Width / crops[i].Height));
                int recWidth = (int)(RecHeight * maxRatio);
                var input = new DenseTensor<float>([batch.Length, 3, RecHeight, recWidth]);
                for (int b = 0; b < batch.Length; b++)
                {
                    SKBitmap crop = crops[batch[b]];
                    int resizedWidth = Math.Max(1, Math.Min(recWidth, (int)Math.Ceiling(RecHeight * (float)crop.Width / crop.Height)));
                    using SKBitmap resized = Resize(crop, resizedWidth, RecHeight);
                    FillTensor(input, b, resized); // the rest stays 0, the normalized mid-gray padding of the reference
                }
                using var results = _recognizer.Run([NamedOnnxValue.CreateFromTensor(_recognizer.InputMetadata.Keys.First(), input)]);
                Tensor<float> output = results.First().AsTensor<float>();
                for (int b = 0; b < batch.Length; b++) texts[batch[b]] = DecodeCtc(output, b);
            }
            return texts;
        }
        finally
        {
            foreach (SKBitmap crop in crops) crop.Dispose();
        }
    }

    private static SKBitmap Crop(SKBitmap image, SKRectI box, bool rotateTall)
    {
        var crop = new SKBitmap(new SKImageInfo(Math.Max(1, box.Width), Math.Max(1, box.Height), SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(crop)) canvas.DrawBitmap(image, -box.Left, -box.Top);
        if (!rotateTall || (float)crop.Height / crop.Width < 1.5f) return crop;
        // Tall boxes are vertical text: rotate 90° counterclockwise like np.rot90.
        var rotated = new SKBitmap(new SKImageInfo(crop.Height, crop.Width, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(rotated))
        {
            canvas.Translate(0, crop.Width);
            canvas.RotateDegrees(-90);
            canvas.DrawBitmap(crop, 0, 0);
        }
        crop.Dispose();
        return rotated;
    }

    private (string Text, float Confidence) DecodeCtc(Tensor<float> output, int batchIndex)
    {
        int steps = output.Dimensions[1], classes = output.Dimensions[2];
        ReadOnlySpan<float> scores = ((DenseTensor<float>)output).Buffer.Span.Slice(batchIndex * steps * classes, steps * classes);
        var text = new StringBuilder();
        double confidence = 0;
        int count = 0, previous = -1;
        for (int t = 0; t < steps; t++)
        {
            ReadOnlySpan<float> step = scores.Slice(t * classes, classes);
            int best = 0;
            float bestValue = step[0];
            for (int c = 1; c < step.Length; c++)
                if (step[c] > bestValue) { bestValue = step[c]; best = c; }
            if (best != 0 && best != previous && best < _characters.Length)
            {
                text.Append(_characters[best]);
                confidence += bestValue;
                count++;
            }
            previous = best;
        }
        float mean = count > 0 ? (float)(confidence / count) : 0;
        return mean >= TextScoreThreshold ? (text.ToString(), mean) : ("", mean);
    }

    // Detection and recognition both take BGR (OpenCV order) normalized to [-1, 1].
    private static DenseTensor<float> ToTensor(SKBitmap bitmap, int width)
    {
        var tensor = new DenseTensor<float>([1, 3, bitmap.Height, width]);
        FillTensor(tensor, 0, bitmap);
        return tensor;
    }

    private static void FillTensor(DenseTensor<float> tensor, int batchIndex, SKBitmap bitmap)
    {
        int height = tensor.Dimensions[2], width = tensor.Dimensions[3], plane = height * width;
        Span<float> buffer = tensor.Buffer.Span.Slice(batchIndex * 3 * plane, 3 * plane);
        ReadOnlySpan<byte> pixels = bitmap.GetPixelSpan();
        int rowBytes = bitmap.RowBytes;
        for (int y = 0; y < bitmap.Height; y++)
        {
            ReadOnlySpan<byte> row = pixels.Slice(y * rowBytes);
            for (int x = 0; x < bitmap.Width; x++)
            {
                int i = y * width + x;
                buffer[i] = row[x * 4] / 127.5f - 1f;
                buffer[plane + i] = row[x * 4 + 1] / 127.5f - 1f;
                buffer[2 * plane + i] = row[x * 4 + 2] / 127.5f - 1f;
            }
        }
    }

    // Boxes whose vertical centres are within 60% of a box height share a line, joined left to right.
    private static string JoinLines(IEnumerable<OcrText> boxes, bool singleLine)
    {
        List<(float Y, List<(int X, string Text)> Parts)> lines = [];
        foreach (var t in boxes.OrderBy(b => b.Box.MidY).ThenBy(b => b.Box.Left))
        {
            float y = t.Box.MidY;
            if (lines.Count > 0 && Math.Abs(lines[^1].Y - y) < t.Box.Height * 0.6f) lines[^1].Parts.Add((t.Box.Left, t.Text));
            else lines.Add((y, [(t.Box.Left, t.Text)]));
        }
        var joined = lines.Select(l => string.Join(" ", l.Parts.OrderBy(p => p.X).Select(p => p.Text)));
        return string.Join(singleLine ? " " : Environment.NewLine, joined);
    }

    public void Dispose()
    {
        _detector.Dispose();
        _recognizer.Dispose();
    }
}
