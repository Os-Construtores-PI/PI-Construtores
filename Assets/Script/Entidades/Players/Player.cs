using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DG.Tweening;
using KinematicCharacterController;
using TMPro;
using Unity.Cinemachine;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Processors;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;
using static Constants.PlayerShakes;
using static TutorialGlobal;

[RequireComponent(typeof(KinematicCharacterMotor), typeof(PlayerInput), typeof(Collider))]
[RequireComponent(typeof(Animator), typeof(AudioSource))]
[DefaultExecutionOrder(-100)]
public class Player : CombatEntities
{
  #region Constantes (Substituição de Magic Values)

  private const float HUD_INIT_DELAY = 0.1f;
  private const float CAMERA_SCAN_BUFFER = 2f;
  private const float RAIL_SCORE_WEIGHT = 0.2f;
  private const float SQR_EPSILON = 0.01f;

  private const string LAYER_OBJECT = "Object";
  private const string LAYER_ENTITY = "Entity";
  private const string LAYER_DEFAULT = "Default";
  private const string LAYER_RUNNING_WALL = "RunningWall";

  private const string TAG_PLAYER = "Player";
  private const string TAG_DASH_HUD = "DashHUDIcon";
  private const string TAG_GAME_CONTROLLER = "GameController";

  #endregion

  #region Movimento - Stats
  private float _speed;

  [HideInInspector, Stat(StatType.Speed)]
  public float Speed
  {
    get => _speed;
    set => _speed = value;
  }

  private float _turnSpeed = 180f;

  public float TurnSpeed
  {
    get => _turnSpeed;
    set => _turnSpeed = value;
  }

  public float InitialSpeed { get; private set; }

  [HideInInspector]
  public float WallSpeedMultiplier;

  [HideInInspector]
  public float Acceleration;

  [HideInInspector]
  public float AccelerationRunning;

  [HideInInspector]
  public float Friction;

  [HideInInspector]
  public float AirFriction;
  #endregion

  #region Movimento - Pulo
  private float _jumpForce;

  [HideInInspector, Stat(StatType.JumpForce)]
  public float JumpForce
  {
    get => _jumpForce;
    set => _jumpForce = value;
  }

  [HideInInspector]
  public int MaxJumpCount;

  [HideInInspector]
  public float WallJumpMultiplier;

  [HideInInspector, Stat(StatType.Gravity)]
  public float GravityValue { get; set; }

  [HideInInspector]
  public float GravityUpMultiplier;

  [HideInInspector]
  public float GravityDownMultiplier;

  [HideInInspector]
  public float MaxFallSpeed;

  [HideInInspector]
  public float InitialGravityValue;
  #endregion

  #region Movimento - Dash
  [HideInInspector]
  public float DashSpeed;

  [HideInInspector]
  public float DashDistance;

  [HideInInspector]
  public float DashCooldown;

  [HideInInspector]
  public ShiftDashScript DashHudScript;
  #endregion

  #region Componentes
  [Header("Componentes")]
  [SerializeField]
  private Transform _cameraTarget;

  [SerializeField]
  private AudioSource _playerAudioSource;

  [SerializeField]
  private GameObject _modelPartsContainer;

  [HideInInspector]
  public PlayerMotor Motor;

  [HideInInspector]
  public CinemachineCamera MainCamera;

  [HideInInspector]
  public CinemachineCamera BoostCamera;

  [HideInInspector]
  public CinemachineInputAxisController _cinemachineInput;

  [HideInInspector]
  public CinemachineOrbitalFollow _cinemachineOrbital;

  public HurtboxComponent HurtboxCollider;

  public Animator AnimatorComponent;

  public PlayerInput PlayerInput;

  protected Camera _myCamera;

  private readonly List<Material> _modelMaterials = new();
  private Tween _damageBlinkTween;

  public void SetCamera(CinemachineCamera mainCam, CinemachineCamera boostCam, Camera camera)
  {
    MainCamera = mainCam;
    MainCamera.ForceCameraPosition(transform.position, transform.rotation);
    BoostCamera = boostCam;
    _myCamera = camera;
  }
  #endregion

  #region State Machines & Estados
  public PlayerStateMachine<Player> LocomotionLayer = new();
  public StackStateMachine<Player> ActionLayer = new();

  [Header("Estados")]
  public PlayerActionStateDash Dash = new();
  public PlayerActionStateInteraction Interaction = new();
  public PlayerActionStateWallSliding WallSliding = new();
  public PlayerActionStateGroundSlam GroundSlam = new();
  public PlayerActionStateBoost Boost = new();
  public PlayerActionStateJump Jump = new();
  public PlayerActionStateRailSlide RailSlide = new();
  public PlayerActionStateTrick Trick = new();

  public readonly PlayerLocomotionStateMoving Moving = new();
  public readonly PlayerLocomotionStateLocked Locked = new();
  public readonly PlayerLocomotionStateHLocked LockedInHorizontal = new();
  #endregion

  #region Estado Interno

  [HideInInspector]
  public Vector3 Direction;

  [HideInInspector]
  public Vector3 DashDirection;

  [HideInInspector]
  public Vector2 MoveInput;

  private PlayerActionStateTrick.TrickDirection _trickInput;

  [HideInInspector]
  public Vector3 LastWallNormal;

  [HideInInspector]
  public bool IsImpulsioned;

  [HideInInspector]
  public bool WallSpeedApplied;

  [HideInInspector]
  public bool TouchingWall;

  [HideInInspector]
  public bool IsDashBlocked;

  [HideInInspector]
  public int CurrentJumpCount = 0;

  [HideInInspector]
  public bool WantsToCancelRailSlide;

  private bool _canDash = true;

  [Stat(StatType.CanDash)]
  public bool CanDash
  {
    get => _canDash;
    set => _canDash = value;
  }

  [HideInInspector]
  public bool IsDashing = false;

  [HideInInspector]
  public float MaxDashCount = 1f;

  [HideInInspector]
  public float CurrentDashCount = 0f;

  [HideInInspector]
  public float DashDuration;

  [HideInInspector]
  public float GroundSlamImpactSpeed { get; set; } = 0f;
  public Transform Model;

  [HideInInspector]
  public DeviceType LastDevice = DeviceType.Keyboard;
  #endregion

  #region Flags de Input - Pulo
  public bool JumpInteractionPressed = false;

  private bool _ignoreJumpUntilReleased;

  public void ConsumeJumpInteraction() => JumpInteractionPressed = false;
  #endregion

  #region Trails
  public TrailsWorker TrailsSystem = new();
  #endregion

  #region Flags de Contexto
  public bool CameraLocked { get; set; } = false;
  public bool IsHardLocked { get; set; } = false;
  public bool IgnoreGameplayInputThisFrame { get; set; } = false;
  public bool WaitForJumpRelease { get; set; } = false;
  public bool BlockJumpByDialogue { get; set; } = false;

  public bool BlockJumpByTutorialTrigger { get; set; } = false;
  #endregion

  #region Boost

  [HideInInspector]
  public UnityEvent<float> BoostChanged = new();

  [HideInInspector]
  public UnityEvent<int> BoostStageChanged = new();

  [HideInInspector]
  public UnityEvent BoostBarGlow = new();

  [HideInInspector]
  public UnityEvent BoostAcquired = new();

  [Header("Boost")]
  [SerializeField]
  private ManualSingleSpawner _boostSpawner;

  [SerializeField]
  private float _maxBoost = 300f;

  [SerializeField]
  private float _initialBoostValue = 100f;

  [SerializeField]
  private float _effectDuration = 0.5f;

  [SerializeField]
  private AnimationCurve _effectCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

  [SerializeField]
  private float _orbitDuration = 0.6f;

  [SerializeField]
  private float _orbitRadius = 1.5f;

  [SerializeField]
  private float _orbitHeight = 0.5f;

  [SerializeField]
  private float _orbitTurns = 1f;

  [SerializeField]
  private float _returnDuration = 0.35f;

  [SerializeField]
  private AnimationCurve _orbitCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

  [SerializeField]
  private AnimationCurve _returnCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

  private sealed class ActiveEffect
  {
    public Coroutine Routine;
    public float Amount;
  }

  private readonly Dictionary<GameObject, ActiveEffect> _activeEffects = new();
  private Vector3 _effectBaseScale;
  private bool _effectScaleCached;
  private const int StageCount = 3;
  private float _boostValue = 0f;
  private int _boostStage = 0;

  public float BoostValue => _boostValue;
  public int BoostStage => _boostStage;
  public int MaxBoostStage => StageCount;
  public float MaxBoostValue => _maxBoost;
  public float StageCapacity => _maxBoost / StageCount;
  public float BoostNormalized => _maxBoost > 0f ? _boostValue / _maxBoost : 0f;

  public void AddBoost(float amount)
  {
    if (amount <= 0f)
      return;
    SetBoost(_boostValue + amount);
  }

  public void AddBoostStage(Transform target = null)
  {
    QueueBoostGain(StageCapacity, target?.position);
  }

  public void AddBoostStage(Vector3 worldOrigin)
  {
    QueueBoostGain(StageCapacity, worldOrigin);
  }

  public void RemoveBoost(float amount)
  {
    if (amount <= 0f)
      return;
    SetBoost(_boostValue - amount);
  }

  public void RemoveBoostStage()
  {
    SetBoost(_boostValue - StageCapacity);
  }

  public void ResetBoost()
  {
    SetBoost(_initialBoostValue);
  }

  private void QueueBoostGain(float amount, Vector3? worldOrigin)
  {
    if (amount <= 0f)
      return;

    if (_boostSpawner == null)
    {
      SetBoost(_boostValue + amount);
      return;
    }

    GameObject effectObject = _boostSpawner.AcquireObject();
    if (effectObject == null)
    {
      SetBoost(_boostValue + amount);
      return;
    }

    if (!_effectScaleCached)
    {
      _effectBaseScale = _boostSpawner.transform.localScale;
      _effectScaleCached = true;
    }

    var effect = new ActiveEffect { Amount = amount };
    _activeEffects[effectObject] = effect;
    effect.Routine = StartCoroutine(BoostEffectRoutine(effectObject, effect, worldOrigin));
  }

  private IEnumerator BoostEffectRoutine(
    GameObject effectObject,
    ActiveEffect effect,
    Vector3? worldOrigin
  )
  {
    Transform effectTransform = effectObject.transform;

    effectObject.SetActive(true);
    effectTransform.localScale = _effectBaseScale;

    if (worldOrigin.HasValue)
      effectTransform.position = worldOrigin.Value;

    Vector3 start = effectTransform.localPosition;
    float startAngle = Mathf.Atan2(start.z, start.x);
    float startRadius = new Vector2(start.x, start.z).magnitude;
    float totalAngle = _orbitTurns * Mathf.PI * 2f;

    float elapsed = 0f;
    Vector3 current = start;

    while (elapsed < _orbitDuration)
    {
      elapsed += Time.deltaTime;
      float t = Mathf.Clamp01(elapsed / _orbitDuration);
      float k = _orbitCurve.Evaluate(t);

      float angle = startAngle + totalAngle * t;
      float radius = Mathf.LerpUnclamped(startRadius, _orbitRadius, k);
      float height = Mathf.LerpUnclamped(start.y, _orbitHeight, k);

      current = new Vector3(Mathf.Cos(angle) * radius, height, Mathf.Sin(angle) * radius);
      effectTransform.localPosition = current;

      yield return null;
    }

    elapsed = 0f;

    while (elapsed < _returnDuration)
    {
      elapsed += Time.deltaTime;
      float k = _returnCurve.Evaluate(Mathf.Clamp01(elapsed / _returnDuration));

      effectTransform.localPosition = Vector3.LerpUnclamped(current, Vector3.zero, k);
      effectTransform.localScale = Vector3.LerpUnclamped(_effectBaseScale, Vector3.zero, k);

      yield return null;
    }

    CompleteEffect(effect);
    ReleaseEffect(effectObject);
  }

  private void CompleteEffect(ActiveEffect effect)
  {
    SetBoost(_boostValue + effect.Amount);
    BoostAcquired.Invoke();
  }

  private void ReleaseEffect(GameObject effectObject)
  {
    _activeEffects.Remove(effectObject);

    Transform effectTransform = effectObject.transform;
    effectTransform.localPosition = Vector3.zero;
    effectTransform.localScale = Vector3.zero;
    _boostSpawner.ReturnObject(effectObject);
  }

  private void CancelBoostEffects(bool applyPending = false)
  {
    if (_activeEffects.Count == 0)
      return;

    var effects = new List<KeyValuePair<GameObject, ActiveEffect>>(_activeEffects);
    foreach (var pair in effects)
    {
      if (pair.Value.Routine != null)
        StopCoroutine(pair.Value.Routine);

      if (applyPending)
        CompleteEffect(pair.Value);

      ReleaseEffect(pair.Key);
    }
  }

  private void SetBoost(float value)
  {
    _boostValue = Mathf.Clamp(value, 0f, _maxBoost);
    BoostChanged.Invoke(BoostNormalized);

    int newStage = CalculateStage(_boostValue);
    if (newStage == _boostStage)
      return;

    _boostStage = newStage;
    BoostStageChanged.Invoke(_boostStage);
  }

  private int CalculateStage(float value)
  {
    if (_maxBoost <= 0f)
      return 0;
    return Mathf.Min(Mathf.FloorToInt(value / StageCapacity), StageCount);
  }

  #endregion Boost
  #region Knockback
  [Header("Knockback")]
  [SerializeField]
  private LayerMask _entitymask;

  [SerializeField]
  private float _knockbackStrength = 20;

  [SerializeField]
  private float _launchStrength = 20;

  #endregion

  #region Score

  [Header("Popups")]
  [SerializeField]
  private TextMeshProUGUI _playerScoreText;

  [SerializeField]
  private RectTransform _scoreRect;

  [SerializeField]
  private float _popScale = 1.25f;

  [SerializeField]
  private float _popDuration = 0.1f;

  [SerializeField]
  private float _countDuration = 0.5f;

  [SerializeField]
  private float _holdDuration = 1f;

  [SerializeField]
  private float _hideDuration = 0.5f;

  private Tween _countTween;
  private Sequence _popSequence;
  private Sequence _hideSequence;
  private int _bufferedScore;
  private int _displayedScore;
  private bool _isVisible;
  private int _currentScore = 0;
  public int CurrentScore => _currentScore;

  public void AddScore(int amount, bool withPopup = false)
  {
    _currentScore += amount;
    if (withPopup)
    {
      ScorePopupSequence(amount);
    }
    GlobalEventBus.Instance.ScoreUpdate.Invoke(ID, _currentScore);
  }

  private void ScorePopupSequence(int amount)
  {
    _bufferedScore += amount;

    _hideSequence?.Kill();
    _popSequence?.Kill();
    _countTween?.Kill();

    if (!_isVisible)
    {
      _isVisible = true;
      _displayedScore = 0;
      _playerScoreText.SetText("0");
      _scoreRect.localScale = Vector3.zero;
    }

    _popSequence = DOTween
      .Sequence()
      .Append(_scoreRect.DOScale(_popScale, _popDuration))
      .Append(_scoreRect.DOScale(1f, _popDuration))
      .SetLink(gameObject);

    _countTween = DOVirtual
      .Int(
        _displayedScore,
        _bufferedScore,
        _countDuration,
        value =>
        {
          _displayedScore = value;
          _playerScoreText.SetText("{0}", value);
        }
      )
      .SetEase(Ease.OutQuad)
      .SetLink(gameObject);

    _hideSequence = DOTween
      .Sequence()
      .AppendInterval(_holdDuration)
      .Append(_scoreRect.DOScale(0f, _hideDuration))
      .OnComplete(ResetScorePopup)
      .SetLink(gameObject);
  }

  private void ResetScorePopup()
  {
    _isVisible = false;
    _bufferedScore = 0;
    _displayedScore = 0;
    _playerScoreText.SetText("0");
  }

  public void SetScore(int amount)
  {
    _currentScore = amount;
    GlobalEventBus.Instance.ScoreUpdate.Invoke(ID, _currentScore);
  }

  public void RemoveScore(int amount)
  {
    _currentScore = Mathf.Max(_currentScore - amount, 0);
    GlobalEventBus.Instance.ScoreUpdate.Invoke(ID, _currentScore);
  }

  #endregion

  #region Combo
  [Header("Combo")]
  [SerializeField]
  private List<ComboStage> _stagesOfCombo = new();

  [SerializeField]
  private List<HitboxComponent> _hitboxes = new();

  [SerializeField, Min(1)]
  private int _maxCombo = 20;

  [SerializeField, Min(1)]
  private int _popupInterval = 5;

  [SerializeField, Min(1)]
  private int _impactInterval = 5;

  private readonly Timer _comboTimer = new();
  private readonly List<ComboPopupType> _comboPopupTypes = new()
  {
    ComboPopupType.Good,
    ComboPopupType.Great,
    ComboPopupType.Awesome,
    ComboPopupType.Radical,
  };

  private int _comboCount;
  private int _highestComboIndex = -1;

  public int HighestComboIndex => _highestComboIndex;

  public void SetHighestComboIndex(int value) => _highestComboIndex = value;

  private int CurrentStageIndex =>
    _comboCount <= 0 ? -1 : Mathf.Min(_comboCount - 1, _stagesOfCombo.Count - 1);

  public int CurrentComboMultiplier =>
    CurrentStageIndex >= 0 ? _stagesOfCombo[CurrentStageIndex].Multiplier : 1;

  private void OnValidate()
  {
    _maxCombo = Mathf.Max(1, _maxCombo);
    _popupInterval = Mathf.Max(1, _popupInterval);
    _impactInterval = Mathf.Max(1, _impactInterval);

    if (_stagesOfCombo.Count > 0 && _maxCombo < _stagesOfCombo.Count)
      Debug.LogWarning(
        $"{name}: _maxCombo ({_maxCombo}) é menor que a quantidade de estágios ({_stagesOfCombo.Count}). Os últimos estágios nunca serão alcançados.",
        this
      );
  }

  private void SetupHitboxCombo()
  {
    foreach (HitboxComponent hb in _hitboxes)
      hb.Hit.AddListener(ComboUp);
  }

  private void ComboTimer()
  {
    if (_comboTimer.Tick(Time.deltaTime))
      ComboDown();
  }

  public void ComboUp()
  {
    if (_stagesOfCombo.Count == 0)
      return;

    bool increased = _comboCount < _maxCombo;
    if (increased)
      _comboCount++;

    int stageIndex = CurrentStageIndex;
    _highestComboIndex = Mathf.Max(_highestComboIndex, stageIndex);
    _comboTimer.Start(_stagesOfCombo[stageIndex].TimeToExitStage);

    ComboPopupType popup = ComboPopupType.None;
    if (increased && _comboCount % _popupInterval == 0)
    {
      int milestoneIndex = _comboCount / _popupInterval - 1;
      popup = _comboPopupTypes[Mathf.Min(milestoneIndex, _comboPopupTypes.Count - 1)];
    }

    GlobalEventBus.Instance.ComboUpdate.Invoke(ID, _comboCount, popup);

    if (increased && _comboCount % _impactInterval == 0)
    {
      ImpactType impact = Motor.IsGrounded ? ImpactType.Slam : ImpactType.Woosh;
      GlobalEventBus.Instance.Impact.Invoke(ID, impact);
    }
  }

  public void ComboDown()
  {
    _comboCount--;

    if (_comboCount <= 0)
    {
      _comboCount = 0;
      _comboTimer.Stop();
      GlobalEventBus.Instance.ComboUpdate.Invoke(ID, 0, ComboPopupType.None);
      return;
    }

    int stageIndex = CurrentStageIndex;
    _comboTimer.Start(_stagesOfCombo[stageIndex].TimeToExitStage);
    GlobalEventBus.Instance.ComboUpdate.Invoke(ID, _comboCount, ComboPopupType.None);
  }

  #endregion

  #region Destructible
  [Header("Destructible")]
  [SerializeField, Min(1)]
  private int _destroyedImpactInterval = 3;

  [SerializeField, Min(0.1f)]
  private float _destroyedDecayTime = 3f;

  private readonly Timer _destroyedTimer = new();

  private int _destroyedCount;

  public int DestroyedCount => _destroyedCount;

  private void OnValidateDestructible()
  {
    _destroyedImpactInterval = Mathf.Max(1, _destroyedImpactInterval);
    _destroyedDecayTime = Mathf.Max(0.1f, _destroyedDecayTime);
  }

  private void DestructibleTimer()
  {
    if (_destroyedTimer.Tick(Time.deltaTime))
      DestructibleDown();
  }

  public void DestructibleUp()
  {
    _destroyedCount++;
    _destroyedTimer.Start(_destroyedDecayTime);

    if (_destroyedCount % _destroyedImpactInterval == 0)
      GlobalEventBus.Instance.Impact.Invoke(ID, ImpactType.Destruction);
  }

  public void DestructibleDown()
  {
    _destroyedCount--;

    if (_destroyedCount <= 0)
    {
      _destroyedCount = 0;
      _destroyedTimer.Stop();
      return;
    }

    _destroyedTimer.Start(_destroyedDecayTime);
  }

  #endregion

  #region Scanners
  [Header("Scanner - Inimigos")]
  [SerializeField, Min(10)]
  private float enemyScanRadius = 10f;

  private const float CameraScanSphereRadius = 8f;
  private const float CameraScanMaxDistance = 150f;
  private const float CameraScanDotThreshold = 0.5f;
  private const float WallScanDistance = 5f;

  private Camera _selectedCamera = null;
  private readonly RaycastHit[] _sphereCastResults = new RaycastHit[20];

  private Scanner<Ray, (bool, RaycastHit)> _cameraScanner;
  private Scanner<Vector3, bool> _enemyScanner;
  private Scanner<(Ray, Ray), RaycastHit?> _wallScanner;

  [Header("Scanner - Trilho")]
  [SerializeField]
  private float _railEntryRadius = 1.2f;

  [SerializeField]
  private float _railEntryMinDot = 0.3f;

  [SerializeField]
  private LayerMask _railLayerMask;

  private Scanner<Vector3, RailObject> _railEntryScanner;
  #endregion

  #region Lock-On
  public ILockable LockedTarget;
  private ILockable _lockCandidate;
  private RaycastHit _lastLockHit;
  private bool _isLockOnActive = false;
  private bool _willLock = true;
  public bool WillLock
  {
    get => _willLock;
    set
    {
      _willLock = value;
      if (!_willLock)
        DisableLockIn();
    }
  }
  protected RaycastHit _playerRayHit;
  #endregion

  #region Interação
  [HideInInspector]
  public InteractableObject InteractionObject;
  protected InteractableObject _lastInteractionObject;
  protected Type _interactionObjectType;
  protected (bool success, RaycastHit hit) _lastValidResult;
  #endregion

  #region Inventário & Coletáveis
  private readonly Inventory _inventory = new();
  public Inventory Inventory => _inventory;

  [Header("Ametistas")]
  [SerializeField]
  private int _amethystScoreMultiplier = 100;

  private int _amethysts = 0;
  public int Amethysts => _amethysts;

  public void SetAmethysts(int value)
  {
    int clamped = Mathf.Max(0, value);
    if (_amethysts == clamped)
      return;

    _amethysts = clamped;
    GlobalEventBus.Instance.AmethystsChanged.Invoke(_amethysts);
  }

  public void AddAmethysts(int amount)
  {
    SetAmethysts(_amethysts + amount);
    AddScore(amount * _amethystScoreMultiplier);
  }

  public bool SpendAmethysts(int amount)
  {
    if (amount <= 0 || _amethysts < amount)
      return false;
    SetAmethysts(_amethysts - amount);
    return true;
  }
  #endregion

  #region Eventos
  public readonly UnityEvent<bool> SpeedLines = new();
  public readonly UnityEvent<bool> RunningShake = new();
  public readonly UnityEvent<int, float, float, float> CustomShake = new();
  #endregion

  #region Sons
  [Header("Sons do Jogador")]
  [SerializeField]
  private List<PlayerSFX> _playerSFX = new();
  public readonly SoundsWorker<PlayerAudioType> PlayerSoundSystem = new();
  #endregion

  #region Ataque
  internal float AttackCooldown;
  public bool CanAttack = true;
  public bool WillAttack = true;

  private void Attack()
  {
    if (CanDash && LockedTarget != null)
    {
      ActionLayer.PushState(Dash, this);
      return;
    }
    if (CanExecuteAttack())
      OnExecuteAttack();
  }

  protected virtual bool CanExecuteAttack() => true;

  protected virtual void OnExecuteAttack() { }
  #endregion

  #region Wall Running
  [Header("Wall Exit")]
  internal float WallExitDuration;
  #endregion

  #region Camera
  [Header("Inverter Y Camera")]
  [SerializeField]
  private bool _willInvertYAxis = false;

  private void SetupCamera()
  {
    foreach (Camera cam in Camera.allCameras)
    {
      if (cam.TryGetComponent(out CameraLogic cameraLogic) && cameraLogic.ID == ID)
      {
        _selectedCamera = cam;
        return;
      }
    }
    Debug.LogError("[Player] Câmera com ID correspondente não encontrada.");
  }

  public void LockCamera(bool state) => CameraLocked = state;
  #endregion

  #region Ciclo de Vida Assíncrono
  private CancellationTokenSource _lifetimeCts;

  public CancellationToken GetCancellationToken() => _lifetimeCts.Token;

  #endregion

  #region Dev Mode (Debug)
  private bool _devInvulnerable = false;

  private void HandleDevModeInput()
  {
    if (Keyboard.current == null)
      return;

    if (Keyboard.current.f5Key.wasPressedThisFrame)
    {
      SceneManager.LoadScene(SceneManager.GetActiveScene().name);
      GameContext.ShowStageIntro = true;
    }

    if (Keyboard.current.f6Key.wasPressedThisFrame)
    {
      _devInvulnerable = !_devInvulnerable;
      HurtboxCollider.TriggerInvulnerability(_devInvulnerable ? float.MaxValue : 0f);
      Debug.Log($"[DevMode] Invulnerabilidade: {_devInvulnerable}");
    }
  }

  #endregion

  #region Unity Lifecycle
  public override void Awake()
  {
    base.Awake();
    canPulse = false;

    _lifetimeCts = new CancellationTokenSource();

    Motor = GetComponent<PlayerMotor>();
    AnimatorComponent = GetComponent<Animator>();
    PlayerInput = GetComponent<PlayerInput>();
    _scoreRect.localScale = Vector3.zero;

    _railLayerMask = LayerMask.GetMask(LAYER_DEFAULT);
    DetectDevice(PlayerInput);
  }

  public override void Start()
  {
    base.Start();
    InitialSpeed = Speed;
    InitialGravityValue = GravityValue;

    DOTween.Init();
    SetVisibilityLockOnOverlay(false);

    _ = SetupHUDDelayedAsync(HUD_INIT_DELAY, _lifetimeCts.Token);

    SetupDashHUD();
    SetupCinemachine();
    SetupScanners();
    SetupModelMaterials();
    SetupDamage();
    SetupHitboxCombo();
    ResetBoost();

    TrailsSystem.InitTrails(transform.Find("Trails"));
    PlayerSoundSystem.Init(_playerSFX, playersfx => playersfx.Type, _playerAudioSource);
    LocomotionLayer.ChangeState(Moving, this);
  }

  public override void Update()
  {
    base.Update();

    HandleDevModeInput();

    ComboTimer();
    DestructibleTimer();

    LocomotionLayer.Update(this);
    ActionLayer.Update(this);
    // print(ActionLayer.CurrentTopState);
    ScanWithCamera();
    ScanRailEntry();
  }

  public void FixedUpdate()
  {
    if (!Motor.enabled)
      return;

    UpdateAnimator();
    LocomotionLayer.FixedUpdate(this);
    ActionLayer.FixedUpdate(this);
    CheckDeathGround();
  }

  private void CheckDeathGround()
  {
    CapsuleCollider capsuleCollider = Motor.Engine.Capsule;
    Vector3 origin = transform.position + capsuleCollider.center;
    float radius = capsuleCollider.radius;

    Collider[] hits = Physics.OverlapSphere(
      origin,
      radius,
      LayerMask.GetMask("DeathZone"),
      QueryTriggerInteraction.Collide
    );

    if (hits.Length <= 0)
      return;

    if (Health > 0)
    {
      Health = 0;
    }
  }

  public virtual void OnDestroy()
  {
    DOTween.Kill(this);
    _countTween?.Kill();
    _popSequence?.Kill();
    _hideSequence?.Kill();

    _lifetimeCts?.Cancel();
    _lifetimeCts?.Dispose();
  }
  #endregion

  #region Helpers de Inicialização
  private void UpdateAnimator()
  {
    Vector3 vel = Motor.Engine.Velocity;
    AnimatorComponent.SetFloat(Constants.AnimatorFloatNames.VelocityY, vel.y);
    if (MoveInput.sqrMagnitude >= 0.1f)
    {
      AnimatorComponent.SetFloat(
        Constants.AnimatorFloatNames.VelocityX,
        new Vector2(vel.x, vel.z).sqrMagnitude
      );
    }
    AnimatorComponent.SetBool(Constants.AnimatorBoolNames.IsGrounded, Motor.IsGrounded);
  }

  private void SetupDashHUD()
  {
    if (DashHudScript != null)
      return;

    GameObject go = GameObject.FindWithTag(TAG_DASH_HUD);
    if (go)
      DashHudScript = go.GetComponent<ShiftDashScript>();
    else
      Debug.LogWarning(
        "[Player] DashHUDIcon não encontrado. Arraste a instância ou coloque a tag."
      );
  }

  private void SetupModelMaterials()
  {
    foreach (Renderer renderer in _modelPartsContainer.GetComponentsInChildren<Renderer>())
    {
      _modelMaterials.Add(renderer.material);
    }
  }

  private void SetupCinemachine()
  {
    InputAction lookAction = InputSystem.actions.FindAction("Look");
    _cinemachineInput = MainCamera.GetComponent<CinemachineInputAxisController>();
    _cinemachineOrbital = MainCamera.GetComponent<CinemachineOrbitalFollow>();
  }

  private void SetupScanners()
  {
    TickDirector.Instance.OnFiveTick.AddListener(_ => _enemyScanner.Scan(transform.position));
    TickDirector.Instance.OnFiveTick.AddListener(_ => ScanWalls());

    _cameraScanner = new Scanner<Ray, (bool, RaycastHit)>(BuildCameraScanner());
    _enemyScanner = new Scanner<Vector3, bool>(ScanEnemies);
    _wallScanner = new Scanner<(Ray, Ray), RaycastHit?>(ScanWallRays);
    _railEntryScanner = new Scanner<Vector3, RailObject>(BuildRailEntryScanner());
  }

  private RaycastHit? ScanWallRays((Ray left, Ray right) rays)
  {
    int mask = LayerMask.GetMask(LAYER_RUNNING_WALL);
    if (
      Physics.Raycast(
        rays.left,
        out RaycastHit hit,
        WallScanDistance,
        mask,
        QueryTriggerInteraction.Ignore
      )
    )
      return hit;
    if (
      Physics.Raycast(rays.right, out hit, WallScanDistance, mask, QueryTriggerInteraction.Ignore)
    )
      return hit;
    return null;
  }

  private bool TryGetTargetPoint(Collider col, Vector3 referencePoint, out Vector3 targetPoint)
  {
    targetPoint = default;

    if (!col.TryGetComponent<ILockable>(out var lockable))
      return false;

    Vector3 lockPoint = lockable.GetLockOnPoint(referencePoint);
    if (Vector3.Distance(referencePoint, lockPoint) > lockable.LockRange)
      return false;

    targetPoint = lockPoint;
    return true;
  }

  private Func<Ray, (bool, RaycastHit)> BuildCameraScanner() =>
    ray =>
    {
      LayerMask targetsMask = LayerMask.GetMask(LAYER_OBJECT, LAYER_ENTITY);
      LayerMask obstacleMask = LayerMask.GetMask(LAYER_DEFAULT);

      int hitCount = Physics.SphereCastNonAlloc(
        ray.origin,
        CameraScanSphereRadius,
        ray.direction,
        _sphereCastResults,
        CameraScanMaxDistance,
        targetsMask,
        QueryTriggerInteraction.Collide
      );

      Collider bestTarget = null;
      Vector3 bestTargetPoint = default;
      float closestDistance = float.MaxValue;

      for (int i = 0; i < hitCount; i++)
      {
        Collider col = _sphereCastResults[i].collider;

        if (col.CompareTag(TAG_PLAYER))
        {
          continue;
        }

        if (!TryGetTargetPoint(col, ray.origin, out Vector3 targetCenter))
        {
          continue;
        }

        float dot = Vector3.Dot(ray.direction.normalized, (targetCenter - ray.origin).normalized);
        if (dot < CameraScanDotThreshold)
        {
          continue;
        }

        float distance = Vector3.Distance(ray.origin, targetCenter);
        if (distance > CameraScanMaxDistance)
        {
          continue;
        }

        bool blocked = Physics.Linecast(
          ray.origin,
          targetCenter,
          obstacleMask,
          QueryTriggerInteraction.Ignore
        );
        if (blocked)
        {
          continue;
        }

        if (distance < closestDistance)
        {
          closestDistance = distance;
          bestTarget = col;
          bestTargetPoint = targetCenter;
        }
      }

      if (bestTarget != null)
      {
        Vector3 finalDir = (bestTargetPoint - ray.origin).normalized;

        bool raycastHit = Physics.Raycast(
          ray.origin,
          finalDir,
          out RaycastHit finalHit,
          CameraScanMaxDistance + CAMERA_SCAN_BUFFER,
          targetsMask | obstacleMask,
          QueryTriggerInteraction.Collide
        );

        if (raycastHit)
        {
          bool isTargetLayer = (targetsMask.value & (1 << finalHit.collider.gameObject.layer)) != 0;

          if (isTargetLayer)
          {
            return (true, finalHit);
          }
        }
      }

      return (false, default);
    };

  private Vector3 _lastRailScanPosition;
  private bool _hasLastRailScanPosition;

  [SerializeField]
  private float _railEntryLookAhead = 0.1f;

  private Func<Vector3, RailObject> BuildRailEntryScanner() =>
    playerPos =>
    {
      if (ActionLayer.GetActive<PlayerActionStateRailSlide>() != null)
      {
        _hasLastRailScanPosition = false;
        return null;
      }

      Vector3 velocity = Motor.Engine.Velocity;

      Vector3 moveDir =
        velocity.sqrMagnitude > SQR_EPSILON
          ? velocity.normalized
          : (
            MoveInput.sqrMagnitude > 0.01f
              ? GetCameraRelativeDirection(MoveInput)
              : transform.forward
          );

      Vector3 previousPos = _hasLastRailScanPosition ? _lastRailScanPosition : playerPos;
      _lastRailScanPosition = playerPos;
      _hasLastRailScanPosition = true;

      Vector3 aheadPos = playerPos + velocity * _railEntryLookAhead;
      Vector3 midPos = (previousPos + playerPos) * 0.5f;

      Span<Vector3> samples = stackalloc Vector3[4];
      samples[0] = previousPos;
      samples[1] = midPos;
      samples[2] = playerPos;
      samples[3] = aheadPos;

      float effectiveRadius = Mathf.Max(_railEntryRadius, 3f);

      RailObject bestRail = null;
      float bestScore = -1f;

      foreach (var rail in RailManager.Rails)
      {
        if (rail.IsOnCooldown)
          continue;

        float bestDistance = float.MaxValue;
        Vector3 bestPoint = default;

        for (int i = 0; i < samples.Length; i++)
        {
          if (!rail.GetNearestPointOnSpline(samples[i], out Vector3 nearestPoint, out _))
            continue;

          float d = Vector3.Distance(samples[i], nearestPoint);
          if (d < bestDistance)
          {
            bestDistance = d;
            bestPoint = nearestPoint;
          }
        }

        if (bestDistance > effectiveRadius)
          continue;

        Vector3 toRail = bestPoint - playerPos;
        float alignment =
          toRail.sqrMagnitude > 0.0001f ? Vector3.Dot(toRail.normalized, moveDir) : 1f;

        float proximityScore = 1f - (bestDistance / effectiveRadius);
        float alignmentScore = alignment > -0.2f ? 1f : 0.3f;
        float score = proximityScore * 0.7f + alignmentScore * 0.3f;

        if (bestDistance < 1f)
          score += 10f;

        if (score > bestScore)
        {
          bestScore = score;
          bestRail = rail;
        }
      }

      return bestRail;
    };

  private void ScanRailEntry()
  {
    var (executed, rail) = _railEntryScanner.Scan(transform.position);
    if (executed && rail != null)
    {
      RailSlide.SetRail(rail.GetComponent<SplineContainer>(), rail);
      ActionLayer.PushState(RailSlide, this);
    }
  }
  #endregion

  #region Input Callbacks
  public void OnMove(InputAction.CallbackContext context)
  {
    if (IgnoreGameplayInputThisFrame)
      return;
    MoveInput = context.ReadValue<Vector2>();
  }

  bool trickArmed = true;

  public void OnTrick(InputAction.CallbackContext context)
  {
    if (IgnoreGameplayInputThisFrame)
      return;

    Vector2 raw = context.ReadValue<Vector2>();
    float trickDeadzone = Trick.TrickDeadzone;
    float deadzoneSqr = trickDeadzone * trickDeadzone;

    if (raw.sqrMagnitude < deadzoneSqr)
    {
      trickArmed = true;
      return;
    }

    if (!trickArmed)
      return;

    if (Motor.IsGrounded)
      return;

    trickArmed = false;

    if (Mathf.Abs(raw.x) > Mathf.Abs(raw.y))
      _trickInput =
        raw.x > 0f
          ? PlayerActionStateTrick.TrickDirection.Right
          : PlayerActionStateTrick.TrickDirection.Left;
    else
      _trickInput =
        raw.y > 0f
          ? PlayerActionStateTrick.TrickDirection.Up
          : PlayerActionStateTrick.TrickDirection.Down;

    ActionLayer.PushState(Trick, this);
  }

  public PlayerActionStateTrick.TrickDirection ConsumeTrickInput()
  {
    var dir = _trickInput;
    _trickInput = PlayerActionStateTrick.TrickDirection.None;
    return dir;
  }

  public void OnDash(InputAction.CallbackContext context)
  {
    if (!context.performed)
      return;

    if (Motor.IsGrounded || ActionLayer.GetActive<PlayerActionStateRailSlide>() != null)
    {
      ActionLayer.PushState(Boost, this);
      return;
    }

    if (!CanDash || CurrentDashCount >= MaxDashCount || IsDashBlocked)
    {
      return;
    }
    ActionLayer.PushState(Dash, this);
  }

  public void OnGroundSlam(InputAction.CallbackContext context)
  {
    if (context.performed && !Motor.IsGrounded)
      ActionLayer.PushState(GroundSlam, this);
  }

  public void OnJump(InputAction.CallbackContext context)
  {
    // Quando o jogador soltar o botão, libera o bloqueio temporário.
    // O botão precisa ser solto antes de poder pular novamente.
    if (context.canceled)
    {
      _ignoreJumpUntilReleased = false;
      return;
    }

    if (!context.started)
      return;

    // Bloqueia o pulo enquanto o jogador está na área
    // ou enquanto o tutorial está ativo.
    if (BlockJumpByTutorialTrigger || _ignoreJumpUntilReleased || GameContext.IsTutorialActive)
    {
      _ignoreJumpUntilReleased = true;
      return;
    }

    if (IsHardLocked || IgnoreGameplayInputThisFrame || BlockJumpByDialogue)
      return;

    if (ActionLayer.GetActive<PlayerActionStateRailSlide>() != null)
      RailSlide.RequestCancel();

    if (!Motor.IsGrounded)
      JumpInteractionPressed = true;

    TryJump();
  }

  public void BlockJumpUntilReleased()
  {
    _ignoreJumpUntilReleased = true;
  }

  public void OnInteract(InputAction.CallbackContext context)
  {
    if (InteractionObject && context.started)
      ActionLayer.PushState(Interaction, this);
    GlobalEventBus.Instance.SkipDialogue.Invoke(this);
  }

  public void OnAttack(InputAction.CallbackContext context)
  {
    if (context.started)
      Attack();
  }

  public void OnPause(InputAction.CallbackContext context)
  {
    if (context.started)
      Pause();
  }

  public void OnEnable()
  {
    PlayerInput.onControlsChanged += DetectDevice;
    DetectDevice(PlayerInput);
  }

  public void OnDisable() => PlayerInput.onControlsChanged -= DetectDevice;

  private void DetectDevice(PlayerInput input)
  {
    GlobalEventBus.Instance.InputUpdate.Invoke(input);
  }
  #endregion

  #region Pulo
  private void TryJump()
  {
    if (DialogueGlobal.Instance != null && DialogueGlobal.Instance.IsDialogueActive)
      return;
    if (CurrentJumpCount >= MaxJumpCount)
      return;
    ActionLayer.PushState(Jump, this);
  }
  #endregion

  #region Lock-On
  private void SetLockOn(ILockable target)
  {
    LockedTarget = target;
    bool active = LockedTarget != null;
    SetVisibilityLockOnOverlay(active);
    _isLockOnActive = active;
  }

  private void SetVisibilityLockOnOverlay(bool set)
  {
    Vector3 targetScreenPosition = set
      ? _myCamera.WorldToScreenPoint(LockedTarget.GetLockOnPoint(transform.position))
      : Vector3.zero;
    GlobalEventBus.Instance.LockOnVisibility.Invoke(ID, set, targetScreenPosition);
  }

  public void DisableLockIn()
  {
    if (!_isLockOnActive)
      return;
    _isLockOnActive = false;
    SetLockOn(null);
  }
  #endregion

  #region Pause
  private void Pause()
  {
    if (TutorialGlobal.Instance != null && TutorialGlobal.Instance.IsTutorialActive)
      return;

    if (DialogueGlobal.Instance != null && DialogueGlobal.Instance.IsDialogueActive)
      return;

    // Abrindo o Pause
    if (!GameContext.IsPaused)
    {
      GlobalEventBus.Instance.Pause.Invoke(true);
      return;
    }

    HudDirector hudDirector = FindFirstObjectByType<HudDirector>();

    if (hudDirector != null)
    {
      List<GameObject> pausePanels = hudDirector.GetPanel(ID, HudPanelType.Pause);

      foreach (GameObject panel in pausePanels)
      {
        if (panel == null || !panel.activeInHierarchy)
          continue;

        // CanvasHUD é o pai do Pause.
        Transform canvasHUD = panel.transform.parent;

        if (canvasHUD == null)
          continue;

        // GameLogic é irmão do Pause, dentro do CanvasHUD.
        Transform gameLogic = canvasHUD.Find("GameLogic");

        if (gameLogic == null)
          continue;

        BasicMenuLogic menuLogic = gameLogic.GetComponent<BasicMenuLogic>();

        if (menuLogic == null)
          continue;

        // Fecha o Pause utilizando a animação do menu.
        menuLogic.ClosePauseWithAnimation();
        return;
      }
    }

    // Alternativa caso não seja possível encontrar o menu.
    GlobalEventBus.Instance.Pause.Invoke(false);
  }
  #endregion

  #region Scan
  private void ScanWalls()
  {
    (bool executed, RaycastHit? hit) = _wallScanner.Scan(
      (new Ray(transform.position, transform.right), new Ray(transform.position, -transform.right))
    );
    if (!executed)
      return;

    if (hit.HasValue)
    {
      ActionLayer.PushState(WallSliding, this);
      LastWallNormal = hit.Value.normal;
    }
    else
    {
      TouchingWall = false;
    }
  }

  private bool ScanEnemies(Vector3 playerPos)
  {
    if (EnemySpawner.Instance == null)
      return false;
    int amount = EnemySpawner.Instance.GetAmountPool();

    for (int i = 0; i < amount; i++)
    {
      GameObject enemy = EnemySpawner.Instance.GetDisabledObject();
      if (enemy != null && Vector3.Distance(enemy.transform.position, playerPos) <= enemyScanRadius)
        enemy.SetActive(true);
    }
    return true;
  }

  protected virtual (bool success, RaycastHit hit) ScanWithCamera()
  {
    if (!_selectedCamera)
    {
      SetupCamera();
      return (false, default);
    }

    Vector3 camForward = Vector3
      .ProjectOnPlane(_selectedCamera.transform.forward, Vector3.up)
      .normalized;
    Ray ray = new(transform.position + Vector3.up * 1.5f, camForward);

    var (executed, result) = _cameraScanner.Scan(ray);

    if (!executed)
      return _lastValidResult;

    if (!result.Item1)
    {
      ClearInteractable();
      DisableLockIn();
      return _lastValidResult = (false, default);
    }

    RaycastHit hit = result.Item2;
    if (hit.collider == null)
    {
      DisableLockIn();
      return (false, default);
    }

    bool foundSomething = false;

    if (WillLock && hit.collider.TryGetComponent(out ILockable lockable) && lockable.CanLock)
    {
      if (hit.distance <= lockable.LockRange)
      {
        SetLockOn(lockable);
        _lockCandidate = lockable;
        _lastLockHit = hit;
        foundSomething = true;
      }
      else
        DisableLockIn();
    }
    else
      DisableLockIn();

    if (hit.collider.TryGetComponent(out InteractableObject interactable))
    {
      if (interactable.IsActive)
      {
        InteractionObject = interactable;
        foundSomething = true;
      }
      else
        ClearInteractable();
    }
    else
      ClearInteractable();

    if (_isLockOnActive && LockedTarget != null)
    {
      float dist = Vector3.Distance(
        transform.position,
        LockedTarget.GetLockOnPoint(transform.position)
      );
      if (dist > LockedTarget.LockRange)
        DisableLockIn();
    }

    return foundSomething ? _lastValidResult = (true, hit) : (false, default);
  }

  private Vector3 GetCameraRelativeDirection(Vector2 input)
  {
    if (_myCamera == null)
      return transform.forward;

    Vector3 camForward = Vector3.ProjectOnPlane(_myCamera.transform.forward, Vector3.up).normalized;
    Vector3 camRight = Vector3.ProjectOnPlane(_myCamera.transform.right, Vector3.up).normalized;

    return (camForward * input.y + camRight * input.x).normalized;
  }

  protected void ClearInteractable()
  {
    InteractionObject = null;
    GlobalEventBus.Instance.ObjectWasSeen.Invoke(ID, false, null);
  }
  #endregion

  #region HUD & Feedback
  private async Awaitable SetupHUDDelayedAsync(float delay, CancellationToken token)
  {
    try
    {
      await Awaitable.WaitForSecondsAsync(delay, token);
      SetupHUD();
    }
    catch (OperationCanceledException) { }
  }

  private void SetupHUD()
  {
    if (!GameObject.FindWithTag(TAG_GAME_CONTROLLER).TryGetComponent(out HudDirector hudDir))
      return;

    CameraLogic tmpCam = hudDir.GetCameraScript(ID);
    SpeedLines.AddListener(tmpCam.SpeedlinesFX);
    BoostAcquired.AddListener(() =>
      hudDir.PlayBurst(
        ID,
        EntityEffectType.PlayerBoostAcquiredEffect,
        onComplete: () => BoostBarGlow.Invoke()
      )
    );
    _OnDamage.AddListener(() =>
      hudDir.CameraShake(ID, Damage.Amplitude, Damage.Frequency, Damage.Duration)
    );
    CustomShake.AddListener(
      (id, amplitude, frequency, duration) => hudDir.CameraShake(id, amplitude, frequency, duration)
    );
    RunningShake.AddListener(active => hudDir.RunningShake(ID, active));
  }
  #endregion

  #region Dano

  private void SetupDamage()
  {
    _OnDamage.AddListener(() =>
    {
      Sequence damageSequence = DOTween.Sequence();
      damageSequence.AppendCallback(() =>
      {
        Collider[] hits = Physics.OverlapSphere(
          transform.position,
          10,
          _entitymask,
          QueryTriggerInteraction.Collide
        );

        Vector3 closestPoint = Vector3.zero;
        float closestSqrDist = float.PositiveInfinity;
        bool found = false;

        foreach (Collider hit in hits)
        {
          if (hit.gameObject == gameObject)
            continue;

          float sqrDist = (hit.transform.position - transform.position).sqrMagnitude;
          if (sqrDist < closestSqrDist)
          {
            closestSqrDist = sqrDist;
            closestPoint = hit.transform.position;
            found = true;
          }
        }

        Motor.Engine.ForceUnground(.5f);

        if (found)
        {
          Vector3 toSelf = transform.position - closestPoint;
          Vector3 horizontalDir = new Vector3(toSelf.x, 0, toSelf.z).normalized;

          Vector3 velocity = _knockbackStrength * horizontalDir + Vector3.up * _launchStrength;
          Motor.AddVelocity(velocity);
        }
      });
      damageSequence.AppendCallback(() =>
      {
        LocomotionLayer.ChangeState(LockedInHorizontal, this);
        ActionLayer.PopEveryState(this);
        HurtboxCollider.TriggerInvulnerability(1000f);

        _damageBlinkTween?.Kill();
        _damageBlinkTween = DOVirtual
          .Float(
            0f,
            -1f,
            0.12f,
            value => _modelMaterials.ForEach(model => model.SetFloat("_Tweak_transparency", value))
          )
          .SetEase(Ease.InOutSine)
          .SetLoops(-1, LoopType.Yoyo);

        Motor.WaitForGrounded(EndDamageBlink);
      });
    });
  }

  private void EndDamageBlink()
  {
    HurtboxCollider.TriggerInvulnerability(2);
    LocomotionLayer.ChangeState(Moving, this);
    DOVirtual.DelayedCall(
      2,
      () =>
      {
        _damageBlinkTween.Kill();
        _damageBlinkTween = null;
        _modelMaterials.ForEach(model => model.SetFloat("_Tweak_transparency", 0f));
      }
    );
  }
  #endregion

  #region Morte
  public override void DeathHandler()
  {
    base.DeathHandler();
    GlobalEventBus.Instance.Death.Invoke();
  }
  #endregion
}
