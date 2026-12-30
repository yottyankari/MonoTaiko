using System;
using System.Threading;
using NAudio.CoreAudioApi;

namespace MonoTaiko;

/// <summary>開発用: MT_PEAK=1 で、このゲームが Windows に出している音の大きさ (0.5 秒ごとの最大) を、記録に書く。</summary>
public static class PeakLog
{
    public static void Start()
    {
        if (Environment.GetEnvironmentVariable("MT_PEAK") != "1") return;
        new Thread(() =>
        {
            try
            {
                using var e = new MMDeviceEnumerator(); using var d = e.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); var m = d.AudioSessionManager;
                while (true)
                {
                    m.RefreshSessions(); float max = 0; double end = Env.Now + 0.5;
                    while (Env.Now < end)
                    {
                        for (int i = 0; i < m.Sessions.Count; i++) if (m.Sessions[i].GetProcessID == Environment.ProcessId) max = Math.Max(max, m.Sessions[i].AudioMeterInformation.MasterPeakValue);
                        Thread.Sleep(5);
                    }
                    Console.WriteLine($"[peak] {Env.Now:0.0} {max:0.000}");
                }
            }
            catch (Exception ex) { Console.WriteLine($"[peak] 測れません ({ex.Message})"); }
        }) { IsBackground = true }.Start();
    }
}
