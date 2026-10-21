using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;
using Debug = UnityEngine.Debug;

// ▶ 를 누르면 Python(care_helper.py)을 자동으로 켜고, ■ 를 누르면 같이 끈다.
// Python 이 출력하는 글자(print)는 Unity Console 에 "[Python] ..." 으로 보여 준다.
// 그래서 터미널이나 검은 창을 따로 볼 필요가 없음.
//
// 처음 한 번만 Inspector 에 두 칸을 채우면 됨
//   Python Exe    : cctv 환경의 python.exe 전체 경로
//                   (Anaconda Prompt 에서  conda activate cctv  ->  where python  첫 줄)
//   Script Folder : care_helper.py 가 들어 있는 care_robot 폴더 전체 경로
public class CarePythonLauncher : MonoBehaviour
{
    [Header(".venv 안의 python.exe (보통은 비워 두고 PythonPaths.txt 사용)")]
    public string pythonExe = "";

    [Header("care_helper.py 가 있는 폴더 (care_robot 폴더)")]
    public string scriptFolder = "";

    [Header("실행할 파일")]
    public string scriptName = "care_helper.py";

    [Header("이 칸을 끄면 자동 실행 안 함 (터미널에서 직접 켤 때)")]
    public bool autoStart = true;

    Process proc;
    bool exitReported;

    // Python 이 출력한 글자를 잠깐 담아 두는 곳 (다른 스레드에서 들어오므로 안전한 큐 사용)
    readonly ConcurrentQueue<string> outLines = new ConcurrentQueue<string>();
    readonly ConcurrentQueue<string> errLines = new ConcurrentQueue<string>();

    void Start()
    {
        if (!autoStart) return;

        // 내 컴퓨터 전용 경로 파일이 있으면 그걸 우선 사용 (팀원마다 경로가 달라서)
        ReadLocalPaths();

        // 복사해 붙일 때 같이 들어온 따옴표("), 공백, 줄바꿈 지우기
        pythonExe = Clean(pythonExe);
        scriptFolder = Clean(scriptFolder);

        // PythonPaths.txt 가 없어도 자동으로 찾기 (팀원 PC 용)
        string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        if (string.IsNullOrEmpty(scriptFolder)) scriptFolder = Path.Combine(project, "care_robot");
        if (string.IsNullOrEmpty(pythonExe)) pythonExe = FindPython(project);

        if (string.IsNullOrEmpty(pythonExe))
        {
            Debug.LogWarning("[CarePythonLauncher] python.exe 를 못 찾아서 Python 자동 실행은 건너뜀 (Unity 혼자 동작: 따라가기/배달은 됨)\n" +
                             "딥러닝을 쓰려면 프로젝트 폴더에 .venv 를 만들거나 (python -m venv .venv), PythonPaths.txt 첫 줄에 python.exe 경로를 적으세요");
            return;
        }
        Debug.Log("[CarePythonLauncher] 사용할 Python: " + pythonExe + "\n스크립트 폴더: " + scriptFolder);
        if (!File.Exists(pythonExe))
        {
            Debug.LogError("[CarePythonLauncher] python.exe 를 찾을 수 없어요. Inspector 의 Python Exe 경로를 확인하세요: " + pythonExe);
            return;
        }
        string script = Path.Combine(scriptFolder, scriptName);
        if (!File.Exists(script))
        {
            Debug.LogError("[CarePythonLauncher] " + scriptName + " 을(를) 찾을 수 없어요. Script Folder 경로를 확인하세요: " + script);
            return;
        }

        try
        {
            var info = new ProcessStartInfo
            {
                FileName = pythonExe,
                Arguments = "-u \"" + script + "\"",     // -u : 출력이 바로바로 나오게
                WorkingDirectory = scriptFolder,          // 그래야 import command_box 등이 됨
                UseShellExecute = false,
                CreateNoWindow = true,                    // 창은 안 띄우고
                RedirectStandardOutput = true,            // 출력은 Unity 로 가져옴
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            // conda activate 를 안 해도 되도록, 환경 안의 필요한 폴더를 PATH 에 넣어 줌
            string envDir = Path.GetDirectoryName(pythonExe);
            string extra = string.Join(";",
                envDir,
                Path.Combine(envDir, "Library", "mingw-w64", "bin"),
                Path.Combine(envDir, "Library", "usr", "bin"),
                Path.Combine(envDir, "Library", "bin"),
                Path.Combine(envDir, "Scripts"));
            info.EnvironmentVariables["PATH"] = extra + ";" + Environment.GetEnvironmentVariable("PATH");
            info.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";   // 한글 깨짐 방지

            proc = new Process { StartInfo = info };
            proc.OutputDataReceived += (s, e) => { if (e.Data != null) outLines.Enqueue(e.Data); };
            proc.ErrorDataReceived += (s, e) => { if (e.Data != null) errLines.Enqueue(e.Data); };
            proc.Start();
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            Debug.Log("[CarePythonLauncher] Python 자동 실행: " + scriptName + "  (Python 출력은 Console 에 [Python] 으로 나옴)");
        }
        catch (Exception e)
        {
            Debug.LogError("[CarePythonLauncher] Python 실행 실패: " + e.Message);
            proc = null;
        }
    }

    // python.exe 자동 찾기: 가상환경(.venv) 우선, 없으면 설치된 Python 3.10, 마지막으로 PATH
    static string FindPython(string project)
    {
        string parent = Path.GetDirectoryName(project) ?? project;
        string local = Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "";
        string[] candidates =
        {
            Environment.GetEnvironmentVariable("CARE_PYTHON") ?? "",
            Path.Combine(project, ".venv", "Scripts", "python.exe"),
            Path.Combine(project, "venv", "Scripts", "python.exe"),
            Path.Combine(project, "care_robot", ".venv", "Scripts", "python.exe"),
            Path.Combine(parent, ".venv", "Scripts", "python.exe"),
            Path.Combine(parent, "object_tracking", ".venv", "Scripts", "python.exe"),
            Path.Combine(local, "Programs", "Python", "Python310", "python.exe"),
            Path.Combine(local, "Python", "pythoncore-3.10-64", "python.exe"),
            @"C:\Python310\python.exe",
        };
        foreach (string c in candidates)
            if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;

        // PATH 에 있는 python.exe (윈도우 스토어 가짜 python 은 제외)
        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string dir in path.Split(';'))
        {
            if (string.IsNullOrWhiteSpace(dir) || dir.Contains("WindowsApps")) continue;
            try
            {
                string c = Path.Combine(dir.Trim(), "python.exe");
                if (File.Exists(c)) return c;
            }
            catch (Exception) { }
        }
        return "";
    }

    // Python 이 출력한 글자를 Unity Console 에 보여 주기 (Debug.Log 는 메인 스레드에서)
    void Update()
    {
        while (outLines.TryDequeue(out string line))
            Debug.Log("[Python] " + line);

        // 에러 출력: 경고/진행 표시도 여기로 오므로 노란색으로
        while (errLines.TryDequeue(out string err))
            Debug.LogWarning("[Python] " + err);

        // Python 이 혼자 꺼졌으면 한 번 알려 주기
        if (proc != null && !exitReported)
        {
            bool exited;
            try { exited = proc.HasExited; } catch { exited = false; }
            if (exited)
            {
                exitReported = true;
                Debug.LogError("[CarePythonLauncher] Python 이 꺼졌어요 (종료 코드 " + proc.ExitCode +
                               "). 바로 위 [Python] 줄에 이유가 있어요");
            }
        }
    }

    // 프로젝트 폴더(Assets 옆)의 PythonPaths.txt 읽기
    //   첫 번째 줄 : python.exe 경로
    //   두 번째 줄 : care_robot 폴더 경로
    //   (# 으로 시작하는 줄과 빈 줄은 무시)
    // 이 파일은 .gitignore 에 넣어서 GitHub 에 안 올림 -> 팀원끼리 경로가 달라도 씬 파일이 안 바뀜
    void ReadLocalPaths()
    {
        string file = Path.Combine(Application.dataPath, "..", "PythonPaths.txt");
        if (!File.Exists(file)) return;

        var lines = new System.Collections.Generic.List<string>();
        foreach (string raw in File.ReadAllLines(file))
        {
            string s = raw.Trim();
            if (s.Length == 0 || s.StartsWith("#")) continue;
            lines.Add(s);
        }
        if (lines.Count >= 1) pythonExe = lines[0];
        if (lines.Count >= 2) scriptFolder = lines[1];
        Debug.Log("[CarePythonLauncher] PythonPaths.txt 의 경로를 사용합니다");
    }

    // 경로 앞뒤의 따옴표, 공백, 줄바꿈 지우기 ("C:\a\b" -> C:\a\b)
    static string Clean(string path)
    {
        if (path == null) return "";
        return path.Replace("\r", "").Replace("\n", "").Replace("\t", "").Trim().Trim('"').Trim();
    }

    // ■ 를 누르면 Python 도 끄기 (웹캠, 마이크도 같이 꺼짐)
    void OnDestroy()
    {
        try
        {
            if (proc != null && !proc.HasExited)
            {
                proc.Kill();
                Debug.Log("[CarePythonLauncher] Python 종료");
            }
        }
        catch (Exception) { }
        proc = null;
    }
}
