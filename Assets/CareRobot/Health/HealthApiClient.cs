using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace SeniorHealth
{
    // 판단 서버(FastAPI) 호출. 모든 메서드는 코루틴이며 결과는 콜백으로 받는다.
    public class HealthApiClient : MonoBehaviour
    {
        public string baseUrl = "http://127.0.0.1:8000";
        public int timeoutSeconds = 5;

        // quiet: 서버가 아직 안 켜졌을 때 실패 로그를 남기지 않는다 (연결 재시도용)
        public IEnumerator RegisterSenior(SeniorProfileDto profile, Action<bool> done, bool quiet = false)
        {
            yield return Post("/seniors", JsonUtility.ToJson(profile), (ok, _) => done?.Invoke(ok), quiet);
        }

        public IEnumerator SendReading(string seniorId, ReadingDto reading, Action<ReadingResultDto> done)
        {
            yield return Post($"/seniors/{seniorId}/readings", JsonUtility.ToJson(reading), (ok, body) =>
                done?.Invoke(ok ? JsonUtility.FromJson<ReadingResultDto>(body) : null));
        }

        public IEnumerator RequestDailyRisk(string seniorId, float simMinute, Action<DailyRiskDto> done)
        {
            var req = new DailyRiskRequestDto { sim_minute = simMinute };
            yield return Post($"/seniors/{seniorId}/daily-risk", JsonUtility.ToJson(req), (ok, body) =>
                done?.Invoke(ok ? JsonUtility.FromJson<DailyRiskDto>(body) : null));
        }

        IEnumerator Post(string path, string json, Action<bool, string> done, bool quiet = false)
        {
            using var req = new UnityWebRequest(baseUrl + path, UnityWebRequest.kHttpVerbPOST);
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = timeoutSeconds;

            yield return req.SendWebRequest();

            bool ok = req.result == UnityWebRequest.Result.Success;
            if (!ok && !quiet) Debug.LogWarning($"[HealthApi] {path} 실패: {req.responseCode} {req.error} {req.downloadHandler.text}");
            done(ok, req.downloadHandler.text);
        }
    }
}
