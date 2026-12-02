using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;

public class ParedeExplosiva : MonoBehaviour, IRespawnable
{
  [Serializable]
  private class Block
  {
    public Block(Rigidbody rb, Collider collider, GameObject go, Vector3 initPos)
    {
      Rb = rb;
      Go = go;
      Collider = collider;
      InitPos = initPos;
    }

    public Rigidbody Rb;
    public Vector3 InitPos;
    public Collider Collider;
    public GameObject Go;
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

  private List<Block> _blocks = new();
  private bool _destroyed = false;
  public bool IsAlive => gameObject.activeInHierarchy;

  private void Start()
  {
    Rigidbody[] rbs = GetComponentsInChildren<Rigidbody>();
    foreach (Rigidbody rb in rbs)
    {
      if (rb.TryGetComponent(out Collider collider))
      {
        _blocks.Add(new(rb, collider, rb.gameObject, rb.transform.position));
      }
    }
  }

  private void OnTriggerEnter(Collider other)
  {
    if (
      other.CompareTag("Player")
      && other.TryGetComponent(out Player player)
      && player.ActionLayer.GetActive<PlayerActionStateBoost>() != null
      && !_destroyed
    )
    {
      player.DestructibleUp();
      _destroyed = true;
      WallExplode(other.transform.position);
    }
  }

  void WallExplode(Vector3 posicaoDoToque)
  {
    foreach (Block block in _blocks)
    {
      block.Rb.isKinematic = false;
      block.Rb.AddExplosionForce(_explosionForce, posicaoDoToque, _explosionRadius, _upsideForce);
      block.Rb.mass = 0.5f;
      block.Collider.enabled = false;
      DOVirtual.DelayedCall(
        _activeInterval,
        () =>
        {
          gameObject.SetActive(false);
        }
      );
    }
  }

  public void Respawn()
  {
    foreach (Block block in _blocks)
    {
      block.Rb.isKinematic = true;
      block.Rb.mass = 0.5f;
      block.Collider.enabled = true;
      gameObject.SetActive(true);
    }
  }
}
