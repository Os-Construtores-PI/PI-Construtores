using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

public class BoostHUD : BarHUD
{
  [Header("Fill Options")]
  [SerializeField]
  private Image _fill;

  [Header("Glow Options")]
  [SerializeField]
  private Color _glowColor = Color.lightBlue;

  [SerializeField]
  private float _glowDuration = 0.25f;

  private Color _fillBaseColor;
  private bool _isGlowing = false;

  protected override void Awake()
  {
    base.Awake();

    if (_fill != null)
      _fillBaseColor = _fill.color;
  }

  public override void BindToPlayer(Player player)
  {
    if (player == null || _slider == null)
      return;

    if (_boundPlayer != null)
    {
      _boundPlayer.BoostChanged.RemoveListener(UpdateSlider);
      _boundPlayer.BoostBarGlow.RemoveListener(PlayGlow);
    }


    _boundPlayer = player;
    _boundPlayer.BoostChanged.AddListener(UpdateSlider);
    _boundPlayer.BoostBarGlow.AddListener(PlayGlow);
    _slider.DOValue(player.BoostValue, 0.35f).SetEase(Ease.OutQuad);
  }

  protected override void UpdateSlider(float normalizedValue)
  {
    if (_slider == null)
      return;

    normalizedValue = Mathf.Clamp01(normalizedValue);

    if (!gameObject.activeInHierarchy)
      gameObject.SetActive(true);

    if (!_isGlowing && normalizedValue >= _slider.value)
      PlayGlow();

    _slider.DOValue(normalizedValue, 0.35f).SetEase(Ease.OutQuad);
  }

  public void PlayGlow()
  {
    if (_fill == null)
      return;

    _fill.DOKill();
    _fill.color = _fillBaseColor;
    _isGlowing = true;

    _fill
      .DOColor(_glowColor, _glowDuration)
      .SetLoops(2, LoopType.Yoyo)
      .OnKill(() => _isGlowing = false);
  }

  private void OnDestroy()
  {
    if (_fill != null)
      _fill.DOKill();

    if (_boundPlayer != null)
    {
      _boundPlayer.BoostChanged.RemoveListener(UpdateSlider);
      _boundPlayer.BoostBarGlow.RemoveListener(PlayGlow);
    }
  }
}
