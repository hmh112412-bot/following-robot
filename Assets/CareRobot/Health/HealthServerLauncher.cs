using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SeniorHealth
{
    // ▶ 를 누르면 건강 판단 서버(cardio/server, uvicorn)를 켜고, ■ 를 누르면 같이 끈다.
    // CarePythonLauncher 와 같은 방식. 서버 출력은 Console 에 "[HealthServer] ..." 로 보인다.
    //   기본 경로: <프로젝트>/cardio/.venv/Scripts/python.exe, <프로젝트>/cardio/server
    public class HealthServerLauncher : MonoBehaviour
    {
        [Header("비워 두면 <프로젝트>/cardio/.venv/Scripts/python.exe")]
        public string pythonExe = "";

        [Header("비워 두면 <프로젝트>/cardio/server")]
        public string serverFolder = "";

        public int port = 8000;

        [Header("이 칸을 끄면 자동 실행 안 함 (터미널에서 직접 켤 때)")]
        public bool autoStart = true;

        Process proc;
        bool exitReported;
        readonly ConcurrentQueue<string> lines = new ConcurrentQueue<string>();

        void Awake()
        {
            if (!autoStart) return;

            string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            if (string.IsNullOrEmpty(pythonExe)) pythonExe = Path.Combine(root, "cardio", ".venv", "Scripts", "python.exe");
            if (string.IsNullOrEmpty(serverFolder)) serverFolder = Path.Combine(root, "cardio", "server");

            if (!File.Exists(pythonExe))
            {
                Debug.LogError("[HealthServer] python.exe 를 찾을 수 없어요: " + pythonExe);
                return;
            }
            if (!File.Exists(Path.Combine(serverFolder, "app.py")))
            {
                Debug.LogError("[HealthServer] app.py 를 찾을 수 없어요: " + serverFolder);
                return;
            }

            try
            {
                var info = new ProcessStartInfo
                {
                    FileName = pythonExe,
                    Arguments = $"-u -m uvicorn app:app --host 127.0.0.1 --port {port}",
                    WorkingDirectory = serverFolder,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                };
                info.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";

                proc = new Process { StartInfo = info };
                proc.OutputDataReceived += (s, e) => { if (e.Data != null) lines.Enqueue(e.Data); };
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null) lines.Enqueue(e.Data); };   // uvicorn 은 로그를 stderr 로 낸다
                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                Debug.Log($"[HealthServer] 판단 서버 자동 실행 (포트 {port})");
            }
            catch (Exception e)
            {
                Debug.LogError("[HealthServer] 서버 실행 실패: " + e.Message);
                proc = null;
            }
        }

        void Update()
        {
            while (lines.TryDequeue(out string line))
            {
                if (line.Contains("Error") || line.Contains("Traceback")) Debug.LogWarning("[HealthServer] " + line);
                else Debug.Log("[HealthServer] " + line);
            }

            if (proc != null && !exitReported)
            {
                bool exited;
                try { exited = proc.HasExited; } catch { exited = false; }
                if (exited)
                {
                    exitReported = true;
                    Debug.LogError("[HealthServer] 서버가 꺼졌어요 (종료 코드 " + proc.ExitCode +
                                   "). fastapi/uvicorn 설치 여부와 바로 위 [HealthServer] 줄을 확인하세요");
                }
            }
        }

        void OnDestroy()
        {
            try
            {
                if (proc != null && !proc.HasExited) proc.Kill();
            }
            catch (Exception) { }
            proc = null;
        }
    }
}
