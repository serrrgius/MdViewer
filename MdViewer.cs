// MdViewer — просмотр Markdown-файлов в браузере.
// Pandoc превращает .md в HTML, программа оборачивает его в шаблон (template.html)
// и открывает в браузере по умолчанию. Без фонового наблюдателя и без блокировок:
// открыл файл — закрыл, всё. Обновить страницу можно вручную (F5).
//
// Запуск:
//   MdViewer.exe                  — выбрать файл в диалоге
//   MdViewer.exe файл.md          — открыть файл
//   MdViewer.exe /register        — связать .md с программой (для текущего пользователя)
//   MdViewer.exe /unregister      — убрать связь
//   MdViewer.exe /check           — диагностика: найден ли pandoc, зарегистрирована ли программа
//   (добавьте /quiet, чтобы не показывать окно с сообщением)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("MdViewer")]
[assembly: AssemblyProduct("MdViewer")]
[assembly: AssemblyVersion("1.0.0.0")]

static class MdViewer
{
    const string AppName = "MdViewer";
    const string ProgId = "MdViewer.Markdown";
    const string UrlScheme = "mdviewer";
    static readonly string[] Extensions = { ".md", ".markdown" };

    // Предохранитель от самозапуска по кругу: больше стольких процессов MdViewer не бывает
    const int MaxProcesses = 10;

    static string OutDir = Path.Combine(Path.GetTempPath(), AppName);

    // UI language follows the Windows UI language: Russian -> ru, everything else -> en
    static bool Ru
    {
        get
        {
            try { return System.Globalization.CultureInfo.CurrentUICulture.Name.StartsWith("ru", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }
    }
    static string T(string en, string ru) { return Ru ? ru : en; }

    [STAThread]
    static int Main(string[] args)
    {
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        try
        {
            int running = Process.GetProcessesByName(AppName).Length;
            if (running > MaxProcesses)
            {
                LogMessage(T(running + " " + AppName + " processes already running - looks like a restart loop, exiting. Args: ",
                    "Запущено уже " + running + " процессов " + AppName + " - похоже на самозапуск по кругу, выходим. Аргументы: ") +
                    string.Join(" ", args));
                return 1;
            }

            if (args.Length > 0 && args[0].Equals("/register", StringComparison.OrdinalIgnoreCase))
                return Register(HasQuiet(args));
            if (args.Length > 0 && args[0].Equals("/unregister", StringComparison.OrdinalIgnoreCase))
                return Unregister(HasQuiet(args));
            if (args.Length > 0 && args[0].Equals("/render", StringComparison.OrdinalIgnoreCase) && args.Length > 1)
            {
                Render(Path.GetFullPath(args[1])); // только собрать HTML, без браузера (для проверки)
                return 0;
            }
            if (args.Length > 0 && args[0].Equals("/check", StringComparison.OrdinalIgnoreCase))
                return Check(HasQuiet(args));
            if (args.Length > 0 && args[0].Equals("/test", StringComparison.OrdinalIgnoreCase))
                return RunTests(HasQuiet(args));

            // Папку с программой перенесли — молча поправляем пути в реестре
            string registered = RegisteredExe();
            if (registered != null && !SamePath(registered, ExePath)) Register(true);

            string mdPath;
            bool editOnly = false; // кнопка «Править» на странице: открыть файл в редакторе, без новой вкладки
            if (args.Length == 0)
            {
                // Первый запуск на этом компьютере — предлагаем связать .md с программой
                if (registered == null &&
                    MessageBox.Show(T("MdViewer is not yet linked to .md files on this computer.\n\nLink now?",
                        "MdViewer ещё не связан с файлами .md на этом компьютере.\n\nСвязать сейчас?"),
                        AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    Register(false);
                mdPath = AskFile();
                if (mdPath == null) return 0;
            }
            else if (args[0].StartsWith(UrlScheme + ":", StringComparison.OrdinalIgnoreCase))
            {
                editOnly = args[0].EndsWith("#edit", StringComparison.OrdinalIgnoreCase);
                mdPath = PathFromUrl(args[0]);
                if (mdPath == null) return 1;
            }
            else
            {
                mdPath = Path.GetFullPath(args[0]);
            }

            if (!File.Exists(mdPath))
            {
                ShowError(T("File not found:\n", "Файл не найден:\n") + mdPath);
                return 1;
            }

            // Свои же страницы и вообще HTML не рендерим: если Windows отдала нам .html,
            // значит .html по ошибке связан с MdViewer, и так начинается бесконечный круг
            if (IsHtml(mdPath) || IsInOutDir(mdPath))
            {
                LogMessage(T("Refusing to open non-Markdown file: ", "Отказ открывать не-Markdown файл: ") + mdPath);
                ShowError(T("MdViewer shows only Markdown, but was given a page:\n", "MdViewer показывает только Markdown, а ему передали страницу:\n") +
                    mdPath + "\n\n" +
                    T("Looks like .html files open through MdViewer. Give them back to the browser: Settings -> Apps -> Default apps -> .html.",
                    "Похоже, файлы .html открываются через MdViewer. Верните их браузеру: Параметры -> Приложения -> Приложения по умолчанию -> .html."));
                return 1;
            }

            string htmlPath = Render(mdPath);
            if (editOnly) OpenInEditor(mdPath);
            else OpenInBrowser(htmlPath);
            return 0;
        }
        catch (Exception ex)
        {
            LogError(ex);
            ShowError(ex.Message + "\n\nДиагностика: MdViewer.exe /check");
            return 1;
        }
    }

    static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }
    static string ExeDir { get { return Path.GetDirectoryName(ExePath); } }

    static bool IsHtml(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == ".html" || ext == ".htm";
    }

    static bool IsInOutDir(string path)
    {
        return SamePath(Path.GetDirectoryName(path), OutDir);
    }

    // ---------- Редактор ----------
    // Кнопка «Править» на странице: VS Code, если установлен, иначе Блокнот.
    // Так человек без VS Code всё равно получит файл, а не «неизвестную схему».
    static void OpenInEditor(string mdPath)
    {
        string[] candidates =
        {
            @"C:\Program Files\Microsoft VS Code\Code.exe",
            @"C:\Program Files (x86)\Microsoft VS Code\Code.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Microsoft VS Code\Code.exe")
        };
        foreach (string exe in candidates)
            if (File.Exists(exe))
            {
                Process.Start(new ProcessStartInfo(exe, "\"" + mdPath + "\"") { UseShellExecute = false });
                return;
            }
        Process.Start(new ProcessStartInfo("notepad.exe", "\"" + mdPath + "\"") { UseShellExecute = false });
    }

    // ---------- Браузер ----------
    // Открываем страницу программой, которая обрабатывает https-ссылки, а не через ассоциацию .html:
    // .html могли по ошибке связать с MdViewer, и тогда он запускал бы сам себя по кругу

    static void OpenInBrowser(string htmlPath)
    {
        string url = new Uri(htmlPath).AbsoluteUri;
        foreach (string scheme in new[] { "https", "http" })
        {
            string cmd = AssocString(1 /* ASSOCSTR_COMMAND */, scheme);
            string exe, arguments;
            if (cmd == null || !SplitCommand(cmd, url, out exe, out arguments) || SamePath(exe, ExePath)) continue;
            Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false });
            return;
        }
        // Браузер для ссылок не задан — пробуем ассоциацию .html, но только если там не мы
        string htmlCmd = AssocString(1, ".html");
        if (htmlCmd != null && htmlCmd.IndexOf(ExePath, StringComparison.OrdinalIgnoreCase) < 0)
        {
            Process.Start(new ProcessStartInfo(htmlPath) { UseShellExecute = true });
            return;
        }
        throw new Exception("Не найден браузер по умолчанию, а файлы .html открываются через сам MdViewer.\n\n" +
            "Выберите браузер: Параметры → Приложения → Приложения по умолчанию.\nСтраница: " + htmlPath);
    }

    // "C:\...\chrome.exe" --single-argument %1  →  exe + аргументы с подставленной ссылкой
    static bool SplitCommand(string cmd, string url, out string exe, out string arguments)
    {
        cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
        var m = Regex.Match(cmd, "^\"([^\"]+)\"\\s*(.*)$");
        if (!m.Success) m = Regex.Match(cmd, @"^(\S+)\s*(.*)$");
        exe = m.Success ? m.Groups[1].Value : null;
        arguments = null;
        if (exe == null || !File.Exists(exe)) return false;

        string rest = m.Groups[2].Value;
        // В ссылке нет пробелов и кавычек (AbsoluteUri их кодирует), так что кавычки не нужны
        if (Regex.IsMatch(rest, "%[1lL]")) arguments = Regex.Replace(rest, "%[1lL]", url.Replace("$", "$$"));
        else arguments = (rest + " " + url).Trim();
        return true;
    }

    static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch (ArgumentException) { return false; }
    }

    // ---------- Рендер ----------

    static string FileId(string mdPath)
    {
        using (var md5 = MD5.Create())
        {
            byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes(mdPath.ToLowerInvariant()));
            return BitConverter.ToString(hash, 0, 6).Replace("-", "").ToLowerInvariant();
        }
    }

    static string HtmlPathFor(string mdPath)
    {
        string name = Regex.Replace(Path.GetFileNameWithoutExtension(mdPath), @"[^\w\-]+", "_");
        if (name.Length > 60) name = name.Substring(0, 60);
        return Path.Combine(OutDir, name + "-" + FileId(mdPath) + ".html");
    }

    static string Render(string mdPath)
    {
        Directory.CreateDirectory(OutDir);

        string text = ReadText(mdPath);
        string frontMatter;
        text = SplitFrontMatter(text, out frontMatter);

        string body = RunPandoc(text);
        if (frontMatter != null)
            body = FrontMatterHtml(frontMatter) + body;

        string dir = Path.GetDirectoryName(mdPath);

        string html = LoadTemplate()
            .Replace("{{title}}", HtmlEncode(Path.GetFileName(mdPath)))
            .Replace("{{base}}", HtmlEncode(new Uri(dir.TrimEnd('\\') + "\\").AbsoluteUri))
            .Replace("{{mdpath}}", HtmlEncode(mdPath))
            .Replace("{{mdpath_js}}", JsString(mdPath))
            .Replace("{{content}}", body);

        string htmlPath = HtmlPathFor(mdPath);
        WriteWithRetry(htmlPath, html);
        return htmlPath;
    }

    static string ReadText(string path)
    {
        byte[] bytes = null;
        for (int i = 0; ; i++)
        {
            try { bytes = File.ReadAllBytes(path); break; }
            catch (IOException) { if (i >= 20) throw; Thread.Sleep(100); }
        }
        // Клод пишет в UTF-8, но старые файлы бывают в windows-1251
        try
        {
            return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1251).GetString(bytes);
        }
    }

    // YAML-шапка (---\nkey: value\n---) — pandoc её молча выкинет, поэтому достаём сами и показываем
    static string SplitFrontMatter(string text, out string frontMatter)
    {
        frontMatter = null;
        var m = Regex.Match(text, @"\A---[ \t]*\r?\n(?<fm>(?:[A-Za-z_][\w\-]*:.*\r?\n)(?:.*\r?\n)*?)---[ \t]*(?:\r?\n|\z)");
        if (!m.Success) return text;
        frontMatter = m.Groups["fm"].Value;
        return text.Substring(m.Length);
    }

    static string FrontMatterHtml(string fm)
    {
        var sb = new StringBuilder("<details class=\"frontmatter\"><summary>Свойства файла</summary><table>");
        string key = null;
        var val = new StringBuilder();
        Action flush = () =>
        {
            if (key == null) return;
            sb.Append("<tr><th>").Append(HtmlEncode(key)).Append("</th><td>")
              .Append(HtmlEncode(val.ToString().Trim())).Append("</td></tr>");
        };
        foreach (string raw in fm.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            var km = Regex.Match(line, @"^([A-Za-z_][\w\-]*):\s?(.*)$");
            if (km.Success)
            {
                flush();
                key = km.Groups[1].Value;
                val.Clear().Append(km.Groups[2].Value);
            }
            else if (key != null)
            {
                val.Append(' ').Append(line.Trim());
            }
        }
        flush();
        return sb.Append("</table></details>\n").ToString();
    }

    const string PandocArgs = "-f gfm+hard_line_breaks -t html5 --wrap=none --katex ";

    static string RunPandoc(string markdown)
    {
        string pandoc = FindPandoc();
        if (pandoc == null)
            throw new Exception("Не найден pandoc.exe.\n\nУстановите pandoc (https://pandoc.org/installing.html) " +
                "или просто положите pandoc.exe рядом с MdViewer.exe.");

        string output, error;
        int code = RunProcess(pandoc, PandocArgs + "--syntax-highlighting=none", markdown, out output, out error);
        // Pandoc старше 3.8 не знает --syntax-highlighting, у него это называлось --no-highlight
        if (code != 0 && error.Contains("syntax-highlighting"))
            code = RunProcess(pandoc, PandocArgs + "--no-highlight", markdown, out output, out error);
        if (code != 0)
            throw new Exception("Pandoc не смог обработать файл:\n" + error.Trim());
        return output;
    }

    static int RunProcess(string exe, string arguments, string input, out string output, out string error)
    {
        var psi = new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        using (var p = Process.Start(psi))
        {
            var err = p.StandardError.ReadToEndAsync();
            var outp = p.StandardOutput.ReadToEndAsync();
            byte[] bytes = new UTF8Encoding(false).GetBytes(input ?? "");
            p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
            p.StandardInput.Close();
            p.WaitForExit();
            output = outp.Result;
            error = err.Result;
            return p.ExitCode;
        }
    }

    static string FindPandoc()
    {
        var candidates = new List<string>
        {
            Path.Combine(ExeDir, "pandoc.exe"),             // «переносной» вариант: pandoc.exe лежит рядом
            Path.Combine(ExeDir, @"pandoc\pandoc.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Pandoc\pandoc.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Pandoc\pandoc.exe"),
            Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? @"C:\Program Files (x86)", @"Pandoc\pandoc.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"scoop\shims\pandoc.exe"),
            Path.Combine(Environment.GetEnvironmentVariable("ProgramData") ?? @"C:\ProgramData", @"chocolatey\bin\pandoc.exe")
        };
        // PATH берём не только у себя, но и свежий из реестра: Проводник помнит старый PATH,
        // пока не перезайти в Windows, и только что установленный pandoc в нём не виден
        string path = Environment.GetEnvironmentVariable("PATH") + ";" +
                      Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) + ";" +
                      Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine);
        foreach (string dir in path.Split(';'))
        {
            string d = Environment.ExpandEnvironmentVariables(dir.Trim().Trim('"'));
            if (d.Length == 0) continue;
            try { candidates.Add(Path.Combine(d, "pandoc.exe")); }
            catch (ArgumentException) { }
        }
        foreach (string c in candidates)
            if (File.Exists(c)) return c;
        return null;
    }

    static string LoadTemplate()
    {
        // Если рядом с exe лежит template.html — берём его (удобно править оформление без пересборки)
        string custom = Path.Combine(ExeDir, "template.html");
        if (File.Exists(custom)) return File.ReadAllText(custom, Encoding.UTF8);

        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("template.html"))
        using (var r = new StreamReader(s, Encoding.UTF8))
            return r.ReadToEnd();
    }

    static void WriteWithRetry(string path, string content)
    {
        for (int i = 0; ; i++)
        {
            try { File.WriteAllText(path, content, new UTF8Encoding(false)); return; }
            catch (IOException) { if (i >= 20) throw; Thread.Sleep(100); }
        }
    }

    static string HtmlEncode(string s)
    {
        return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
    }

    static string JsString(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (char c in s)
        {
            if (c == '\\' || c == '"') sb.Append('\\').Append(c);
            else if (c < 0x20 || c == '<' || c == '>' || c == '&') sb.AppendFormat("\\u{0:x4}", (int)c);
            else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }

    // ---------- Ссылки mdviewer:///D:/путь/файл.md (переходы между .md-файлами со страницы) ----------

    static string PathFromUrl(string url)
    {
        string rest = url.Substring(UrlScheme.Length + 1).TrimStart('/');
        rest = Uri.UnescapeDataString(rest).Replace('/', '\\');
        int hash = rest.IndexOf('#');
        if (hash >= 0) rest = rest.Substring(0, hash);

        // Только локальные диски и только markdown: сетевые пути (\\server) не пускаем,
        // иначе чужой сайт мог бы заставить Windows постучаться на свой сервер
        if (!Regex.IsMatch(rest, @"^[A-Za-z]:\\") || rest.Contains("..")) return null;
        if (Array.IndexOf(Extensions, Path.GetExtension(rest).ToLowerInvariant()) < 0) return null;
        return rest;
    }

    // ---------- Регистрация в Windows (HKCU, права администратора не нужны) ----------

    static bool HasQuiet(string[] args)
    {
        return Array.Exists(args, a => a.Equals("/quiet", StringComparison.OrdinalIgnoreCase));
    }

    static int Register(bool quiet)
    {
        string exe = Assembly.GetExecutingAssembly().Location;
        string cmd = "\"" + exe + "\" \"%1\"";

        using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId))
        {
            k.SetValue("", "Документ Markdown");
            k.CreateSubKey("DefaultIcon").SetValue("", "\"" + exe + "\",0");
            k.CreateSubKey(@"shell\open\command").SetValue("", cmd);
        }

        foreach (string ext in Extensions)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext))
            {
                k.SetValue("", ProgId);
                k.CreateSubKey("OpenWithProgids").SetValue(ProgId, new byte[0], RegistryValueKind.None);
            }
            // Пункт в контекстном меню — работает, даже если потом .md заберёт другая программа
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\SystemFileAssociations\" + ext + @"\shell\" + AppName))
            {
                k.SetValue("", T("Open in MdViewer", "Открыть в MdViewer"));
                k.SetValue("Icon", "\"" + exe + "\",0");
                k.CreateSubKey("command").SetValue("", cmd);
            }
        }

        // Чтобы программа была в списке «Открыть с помощью → Выбрать другое приложение»
        using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\" + Path.GetFileName(exe)))
        {
            k.SetValue("FriendlyAppName", T("MdViewer - Markdown viewer", "MdViewer - просмотр Markdown"));
            k.CreateSubKey("DefaultIcon").SetValue("", "\"" + exe + "\",0");
            k.CreateSubKey(@"shell\open\command").SetValue("", cmd);
            using (var t = k.CreateSubKey("SupportedTypes"))
                foreach (string ext in Extensions) t.SetValue(ext, "");
        }

        using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + UrlScheme))
        {
            k.SetValue("", "URL:MdViewer");
            k.SetValue("URL Protocol", "");
            k.CreateSubKey("DefaultIcon").SetValue("", "\"" + exe + "\",0");
            k.CreateSubKey(@"shell\open\command").SetValue("", cmd);
        }

        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        // Windows 10/11 не даёт программам самим назначать себя «по умолчанию» — это делает пользователь
        if (!quiet) MessageBox.Show(T("MdViewer registered.\n\n" +
            "To open .md files with a double-click: right-click a file -> Open with -> Choose another app -> MdViewer -> Always.\n\n" +
            "There is also an Open in MdViewer item in the context menu (in Windows 11 - under Show more options).",
            "MdViewer зарегистрирован.\n\n" +
            "Чтобы .md открывались двойным кликом: правый клик по файлу -> Открыть с помощью -> " +
            "Выбрать другое приложение -> MdViewer -> Всегда.\n\n" +
            "А ещё в контекстном меню появился пункт Открыть в MdViewer " +
            "(в Windows 11 - под Показать дополнительные параметры)."),
            AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        return 0;
    }

    static int Unregister(bool quiet)
    {
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + ProgId, false);
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + UrlScheme, false);
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Applications\" +
            Path.GetFileName(Assembly.GetExecutingAssembly().Location), false);
        foreach (string ext in Extensions)
        {
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\SystemFileAssociations\" + ext + @"\shell\" + AppName, false);
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ext, true))
            {
                if (k == null) continue;
                if (ProgId.Equals(k.GetValue("") as string)) k.DeleteValue("", false);
                using (var o = k.OpenSubKey("OpenWithProgids", true))
                    if (o != null) o.DeleteValue(ProgId, false);
            }
        }
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        if (!quiet) MessageBox.Show(T("Link to .md files removed.", "Связь с файлами .md удалена."), AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        return 0;
    }

    // Какой exe сейчас прописан в реестре (null — программа не зарегистрирована)
    static string RegisteredExe()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ProgId + @"\shell\open\command"))
        {
            if (k == null) return null;
            var m = Regex.Match(k.GetValue("") as string ?? "", "^\"([^\"]+)\"");
            return m.Success ? m.Groups[1].Value : null;
        }
    }

    // ---------- Диагностика: MdViewer.exe /check ----------

    static int Check(bool quiet)
    {
        var sb = new StringBuilder();
        sb.AppendLine(T("Program: ", "Программа: ") + ExePath);
        using (var nt = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            sb.AppendLine(T("Windows build ", "Windows, сборка ") + (nt == null ? "?" : nt.GetValue("CurrentBuild") + " " + nt.GetValue("DisplayVersion")) +
                ", .NET " + Environment.Version);
        sb.AppendLine();

        string pandoc = FindPandoc();
        if (pandoc == null)
        {
            sb.AppendLine(T("✗ Pandoc not found. Install it or put pandoc.exe next to MdViewer.exe.",
                "✗ Pandoc не найден. Установите его или положите pandoc.exe рядом с MdViewer.exe."));
        }
        else
        {
            string ver, err;
            RunProcess(pandoc, "--version", "", out ver, out err);
            sb.AppendLine("✓ Pandoc: " + pandoc);
            sb.AppendLine("   " + (ver.Split('\n')[0].Trim()));
            var vm = Regex.Match(ver, @"pandoc\s+(\d+)\.(\d+)");
            if (vm.Success && (int.Parse(vm.Groups[1].Value) < 3 || (int.Parse(vm.Groups[1].Value) == 3 && int.Parse(vm.Groups[2].Value) < 8)))
                sb.AppendLine(T("   ⚠ Pandoc version below 3.8: --no-highlight fallback is used, still works.",
                    "   ⚠ Версия pandoc ниже 3.8: используется --no-highlight (старый синтаксис), всё равно работает."));
            try
            {
                RunPandoc("# Check\n\n| a | b |\n|---|---|\n| 1 | 2 |\n\n```bsl\nСообщить(1);\n```\n");
                sb.AppendLine(T("✓ Test conversion passed", "✓ Пробная конвертация прошла"));
            }
            catch (Exception ex)
            {
                sb.AppendLine(T("✗ Test conversion: ", "✗ Пробная конвертация: ") + ex.Message);
            }
        }

        try
        {
            Directory.CreateDirectory(OutDir);
            string probe = Path.Combine(OutDir, "probe.tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            sb.AppendLine(T("✓ Pages folder: ", "✓ Папка для страниц: ") + OutDir);
        }
        catch (Exception ex)
        {
            sb.AppendLine(T("✗ Cannot write to ", "✗ Не удаётся писать в ") + OutDir + ": " + ex.Message);
        }

        sb.AppendLine();
        string reg = RegisteredExe();
        if (reg == null) sb.AppendLine(T("✗ Not registered - run MdViewer.exe /register", "✗ Не зарегистрирован - запустите MdViewer.exe /register"));
        else if (!SamePath(reg, ExePath)) sb.AppendLine(T("✗ Different path in registry: ", "✗ В реестре другой путь: ") + reg + T(" (will be fixed on next launch)", " (исправится при следующем запуске)"));
        else sb.AppendLine(T("✓ Registered in Windows", "✓ Зарегистрирован в Windows"));

        string opener = AssocString(4 /* ASSOCSTR_FRIENDLYAPPNAME */, ".md");
        bool isOurs = RegisteredDefault();
        sb.AppendLine((isOurs ? "✓" : "✗") + T(" Double-click on .md opens: ", " Двойной клик по .md открывает: ") + (opener ?? T("not set", "не задано")) +
            (isOurs ? "" : T("\n   -> Right-click .md -> Open with -> Choose another app -> MdViewer -> Always",
                "\n   -> ПКМ по .md -> Открыть с помощью -> Выбрать другое приложение -> MdViewer -> Всегда")));

        string browser = AssocString(1, "https");
        string browserExe, unused;
        bool browserOk = browser != null && SplitCommand(browser, "about:blank", out browserExe, out unused) &&
                         !SamePath(browserExe, ExePath);
        sb.AppendLine((browserOk ? T("✓ Browser: ", "✓ Браузер: ") + AssocString(4, "https") : T("✗ Default browser not found", "✗ Браузер по умолчанию не найден")) +
            (browserOk ? "" : T("\n   -> Settings -> Apps -> Default apps -> pick a browser",
                "\n   -> Параметры -> Приложения -> Приложения по умолчанию -> выбрать браузер")));

        string htmlCmd = AssocString(1, ".html");
        if (htmlCmd != null && htmlCmd.IndexOf(ExePath, StringComparison.OrdinalIgnoreCase) >= 0)
            sb.AppendLine(T("✗ .html files open through MdViewer - that should not be\n   -> Settings -> Apps -> Default apps -> .html -> browser",
                "✗ Файлы .html открываются через MdViewer - так быть не должно\n   -> Параметры -> Приложения -> Приложения по умолчанию -> .html -> браузер"));

        string log = Path.Combine(OutDir, "error.log");
        if (File.Exists(log))
        {
            string text = File.ReadAllText(log, Encoding.UTF8).TrimEnd();
            int last = text.LastIndexOf("\r\n\r\n", StringComparison.Ordinal);
            string lastError = last >= 0 ? text.Substring(last).Trim() : text;
            if (lastError.Length > 600) lastError = lastError.Substring(0, 600) + "…";
            sb.AppendLine().AppendLine(T("Last error (", "Последняя ошибка (") + log + "):").AppendLine(lastError);
        }

        File.WriteAllText(Path.Combine(OutDir, "check.txt"), sb.ToString(), Encoding.UTF8);
        if (quiet) return 0;
        sb.AppendLine().Append(T("Ctrl+C - copy this text.", "Ctrl+C - скопировать этот текст."));
        MessageBox.Show(sb.ToString(), AppName + T(" - diagnostics", " - диагностика"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        return 0;
    }

    static bool RegisteredDefault()
    {
        string cmd = AssocString(1 /* ASSOCSTR_COMMAND */, ".md");
        return cmd != null && cmd.IndexOf(ExePath, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // ---------- Автотесты: MdViewer.exe /test ----------
    // Рендерят временные .md-файлы через /render и проверяют HTML.
    // Не нужен браузер и реестр: только pandoc + шаблон.
    static int RunTests(bool quiet)
    {
        int passed = 0, failed = 0;
        var sb = new StringBuilder();
        Directory.CreateDirectory(OutDir);
        string testDir = Path.Combine(OutDir, "tests");
        Directory.CreateDirectory(testDir);

        Action<string, bool, string> report = (name, ok, detail) =>
        {
            if (ok) { passed++; sb.AppendLine("✓ " + name); }
            else { failed++; sb.AppendLine("✗ " + name + (detail != null ? " — " + detail : "")); }
        };

        if (FindPandoc() == null)
        {
            report(T("pandoc found", "pandoc найден"), false, T("not found", "не найден"));
            sb.AppendLine();
            sb.AppendLine(T("Skipped: without pandoc rendering does not work.", "Пропущено: без pandoc рендер не работает."));
        }
        else
        {
            report(T("pandoc found", "pandoc найден"), true, null);

            var cases = new[]
            {
                new { Name = T("heading", "заголовок"), Md = "# Heading\n\nText.\n", Must = new[] { "<h1" }, MustNot = new[] { "# Heading" } },
                new { Name = T("table", "таблица"), Md = "| a | b |\n|---|---|\n| 1 | 2 |\n", Must = new[] { "<table", "<th" }, MustNot = new[] { "| a | b |" } },
                new { Name = T("task list", "задача"), Md = "- [ ] todo\n- [x] done\n", Must = new[] { "task-list", "checked" }, MustNot = new string[0] },
                new { Name = "NOTE", Md = "> [!NOTE]\n> Note.\n", Must = new[] { "class=\"note\"", "Note." }, MustNot = new string[0] },
                new { Name = T("bsl code", "код bsl"), Md = "```bsl\nСообщить(1);\n```\n", Must = new[] { "<pre", "Сообщить(1);" }, MustNot = new string[0] },
                new { Name = T("Cyrillic", "кириллица"), Md = "# Привет, мир!\n\nПроверка кодировки.\n", Must = new[] { "Привет, мир!", "Проверка кодировки." }, MustNot = new string[0] },
                new { Name = T("front matter", "фронт-шапка"), Md = "---\ntitle: Test\n---\n\n# Body\n", Must = new[] { "frontmatter", "title" }, MustNot = new string[0] },
                new { Name = T("footnote", "сноска"), Md = "Text[^1].\n\n[^1]: Footnote.\n", Must = new[] { "footnote", "Footnote." }, MustNot = new string[0] },
            };
            foreach (var c in cases)
            {
                string path = Path.Combine(testDir, "case-" + c.Name + ".md");
                File.WriteAllText(path, c.Md, new UTF8Encoding(false));
                try
                {
                    string htmlPath = Render(path);
                    string html = File.ReadAllText(htmlPath, Encoding.UTF8);
                    string why = null;
                    foreach (string m in c.Must) if (!html.Contains(m)) { why = T("missing: ", "нет: ") + m; break; }
                    if (why == null) foreach (string m in c.MustNot) if (html.Contains(m)) { why = T("raw text left: ", "лишний сырой текст: ") + m; break; }
                    report(c.Name, why == null, why);
                }
                catch (Exception ex) { report(c.Name, false, ex.Message); }
            }
        }

        sb.AppendLine();
        sb.AppendLine(T("Total: " + passed + " passed, " + failed + " failed.", "Итого: " + passed + " прошло, " + failed + " не прошло."));
        File.WriteAllText(Path.Combine(OutDir, "test.txt"), sb.ToString(), Encoding.UTF8);
        if (quiet) return failed == 0 ? 0 : 1;
        MessageBox.Show(sb.ToString(), AppName + T(" - tests", " - тесты"), MessageBoxButtons.OK,
            failed == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        return failed == 0 ? 0 : 1;
    }

    static string AssocString(int what, string ext)
    {
        var sb = new StringBuilder(1024);
        uint len = 1024;
        return AssocQueryString(0, what, ext, null, sb, ref len) == 0 ? sb.ToString() : null;
    }

    static void LogError(Exception ex)
    {
        LogMessage(ex.ToString());
    }

    static void LogMessage(string message)
    {
        try
        {
            Directory.CreateDirectory(OutDir);
            var log = new FileInfo(Path.Combine(OutDir, "error.log"));
            if (log.Exists && log.Length > 512 * 1024) log.Delete();
            File.AppendAllText(log.FullName,
                DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss") + "  " + message + "\r\n\r\n", Encoding.UTF8);
        }
        catch { }
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern uint AssocQueryString(int flags, int str, string assoc, string extra, StringBuilder output, ref uint length);

    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);

    // ---------- Мелочи ----------

    static string AskFile()
    {
        using (var dlg = new OpenFileDialog())
        {
            dlg.Title = T("Open a Markdown file", "Открыть Markdown-файл");
            dlg.Filter = T("Markdown (*.md;*.markdown)|*.md;*.markdown|All files (*.*)|*.*",
                "Markdown (*.md;*.markdown)|*.md;*.markdown|Все файлы (*.*)|*.*");
            return dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null;
        }
    }

    static void ShowError(string message)
    {
        MessageBox.Show(message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
