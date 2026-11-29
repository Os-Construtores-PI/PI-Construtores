using System;
using System.Threading;
using UnityEngine;

public class EffectWorker : MonoBehaviour
{
  [SerializeField]
  private EntityEffectType effectType;

  [SerializeField]
  private float defaultDuration = 1f;

  [SerializeField]
  private bool loop;

  [SerializeField]
  private float burstLightDuration = 0.1f;

  [SerializeField]
  private float maxBurstWait = 5f;

  private CancellationTokenSource _burstCts;
  private int _activeBursts;
  private ParticleSystem[] _systems;
  private Light[] _lights;
  private CancellationTokenSource _cts;

  public EntityEffectType EffectType => effectType;
  public bool IsPlaying => _cts != null || _activeBursts > 0;

  private void Awake()
  {
    Cache();
    StopSystems();
  }

  [ContextMenu("Recache")]
  private void Cache()
  {
    _systems = GetComponentsInChildren<ParticleSystem>(true);
    _lights = GetComponentsInChildren<Light>(true);

    foreach (ParticleSystem ps in _systems)
    {
      ParticleSystem.MainModule main = ps.main;
      main.playOnAwake = false;
    }
  }

  public async void Play(float duration = 0f, Action onComplete = null)
  {
    if (_systems == null)
      Cache();

    if (_systems.Length == 0 || !isActiveAndEnabled)
      return;

    CancelToken();
    StopSystems();

    CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(
      destroyCancellationToken
    );
    _cts = cts;
    float time = duration > 0f ? duration : defaultDuration;
    bool endless = loop && duration <= 0f;

    try
    {
      await Awaitable.NextFrameAsync(cts.Token);

      foreach (ParticleSystem ps in _systems)
      {
        if (!ps)
          continue;

        ps.Clear(false);
        ps.Simulate(0f, false, true);
        ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = ps.main;
        main.duration = time;
        main.loop = endless;

        ps.Play(false);
      }

      SetLights(true);

      if (endless)
        return;

      await Awaitable.WaitForSecondsAsync(time, cts.Token);
    }
    catch (OperationCanceledException)
    {
      return;
    }

    if (_cts != cts)
      return;

    CancelToken();
    StopSystems();
    onComplete?.Invoke();
  }
  public async void PlayBurst(int count = 0, Action onComplete = null)
  {
    if (_systems == null)
      Cache();

    if (_systems.Length == 0 || !isActiveAndEnabled)
      return;

    if (_burstCts == null)
      _burstCts = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);

    CancellationToken token = _burstCts.Token;
    _activeBursts++;

    try
    {
      foreach (ParticleSystem ps in _systems)
      {
        if (!ps)
          continue;

        if (count > 0)
        {
          ps.Emit(count);

          if (!ps.isPlaying)
            ps.Play(false);
        }
        else
        {
          ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
          ps.Play(false);
        }
      }

      if (burstLightDuration > 0f)
      {
        SetLights(true);
        await Awaitable.WaitForSecondsAsync(burstLightDuration, token);
        SetLights(false);
      }

      float deadline = Time.time + maxBurstWait;

      while (IsAnyAlive() && Time.time < deadline)
        await Awaitable.NextFrameAsync(token);
    }
    catch (OperationCanceledException)
    {
      return;
    }
    finally
    {
      _activeBursts--;
    }

    onComplete?.Invoke();
  }
  private void OnDestroy()
  {
    CancelToken();
    CancelBurstToken();
  }

  public void Stop()
  {
    if (_systems == null)
      Cache();

    CancelToken();
    CancelBurstToken();
    StopSystems();
  }

  private void CancelToken()
  {
    if (_cts == null)
      return;

    _cts.Cancel();
    _cts.Dispose();
    _cts = null;
  }

  private void StopSystems()
  {
    foreach (ParticleSystem ps in _systems)
    {
      if (!ps)
        continue;

      ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
      ps.Clear(true);
      ps.Simulate(0f, true, true);
      ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    SetLights(false);
  }

  private void SetLights(bool state)
  {
    foreach (Light light in _lights)
      if (light)
        light.enabled = state;
  }

  private bool IsAnyAlive()
  {
    foreach (ParticleSystem ps in _systems)
      if (ps && ps.IsAlive(true))
        return true;

    return false;
  }

  private void CancelBurstToken()
  {
    if (_burstCts == null)
      return;

    _burstCts.Cancel();
    _burstCts.Dispose();
    _burstCts = null;
  }
}
