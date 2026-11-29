using UnityEngine;

public class EffectsWorkerHolder : MonoBehaviour
{
  [SerializeField]
  private Transform _holder;
  public EffectsWorker EffectsWorker { get; private set; } = new();
  void Awake()
  {
    if (_holder == null) _holder = transform;
    EffectsWorker.InitEffects(_holder);
  }
}
