using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;

public class ParedeExplosiva : MonoBehaviour, IRespawnable
{
  private class Block
  {
    public Block(Rigidbody rb, Collider collider, Vector3 initPos, Quaternion initRot)
    {
      Rb = rb;
      Collider = collider;
      InitPos = initPos;
      InitRot = initRot;
    }

    public Rigidbody Rb;
    public Collider Collider;
    public Vector3 InitPos;
    public Quaternion InitRot;
  }

  [Header("Explosion Settings")]
  [SerializeField]
  private float _explosionForce = 300f;

  [SerializeField]
  private float _explosionRadius = 5f;

  [SerializeField]
  private float _upsideForce = 1f;

  [SerializeField]
  private float _activeInterval = 2f;

  [Header("Camera Shake Settings")]
  [SerializeField]
  private bool _useCameraShake = true;

  [SerializeField, Min(0f)]
  private float _shakeAmplitude = 1f;

  [SerializeField, Min(0f)]
  private float _shakeFrequency = 10f;

  [SerializeField, Min(0f)]
  private float _shakeDuration = 0.3f;

  private readonly List<Block> _blocks = new();
  private Tween _disableTween;
  private bool _destroyed = false;

  public bool IsAlive => gameObject.activeInHierarchy;

  private void Start()
  {
    Rigidbody[] rbs = GetComponentsInChildren<Rigidbody>();
    foreach (Rigidbody rb in rbs)
    {
      if (rb.TryGetComponent(out Collider collider))
      {
        _blocks.Add(new(rb, collider, rb.transform.position, rb.transform.rotation));
      }
    }
  }

  private void OnTriggerEnter(Collider other)
  {
    if (_destroyed || !other.CompareTag("Player"))
      return;

    if (
      !other.TryGetComponent(out Player player)
      || (player.ActionLayer.GetActive<PlayerActionStateBoost>() == null && player.ActionLayer.GetActive<PlayerActionStateDash>() == null)
    )
      return;

    _destroyed = true;
    player.DestructibleUp();

    if (_useCameraShake)
      player.CustomShake.Invoke(_shakeAmplitude, _shakeFrequency, _shakeDuration);

    WallExplode(other.transform.position);
  }

  private void WallExplode(Vector3 touchPosition)
  {
    foreach (Block block in _blocks)
    {
      block.Rb.isKinematic = false;
      block.Rb.mass = 0.5f;
      block.Collider.enabled = false;
      block.Rb.AddExplosionForce(_explosionForce, touchPosition, _explosionRadius, _upsideForce);
    }

    _disableTween?.Kill();
    _disableTween = DOVirtual.DelayedCall(_activeInterval, () => gameObject.SetActive(false));
  }

  public void Respawn()
  {
    _disableTween?.Kill();
    _destroyed = false;
    gameObject.SetActive(true);

    foreach (Block block in _blocks)
    {
      block.Rb.linearVelocity = Vector3.zero;
      block.Rb.angularVelocity = Vector3.zero;
      block.Rb.isKinematic = true;
      block.Rb.mass = 0.5f;
      block.Rb.transform.SetPositionAndRotation(block.InitPos, block.InitRot);
      block.Collider.enabled = true;
    }
  }
}
