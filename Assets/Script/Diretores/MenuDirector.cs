using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class MenuDirector : MonoBehaviour
{
  [Header("Canvas Raiz")]
  [SerializeField]
  private Transform canvasRoot;

  [SerializeField]
  private GameObject _continueButton;

  [SerializeField]
  private GameObject _newGame;

  [SerializeField]
  private Scrollbar _rankingScrollbar;

  [SerializeField]
  private float selectedPressedDuration = 0.12f;

  [Header("Atrase para Carregar a Fase")]
  [SerializeField] private float _sceneLoadDelay = 0.5f;



  [System.Serializable]
  private struct PanelSelectable
  {
    public MenuPanelTypes panel;
    public GameObject selectable;
  }

  [Header("Objeto Selecionado Padrão por Painel")]
  [Tooltip(
    "Objeto que será selecionado quando o painel terminar de ser exibido/transicionado. Se não for definido, cai no fallback (primeiro botão interagível)."
  )]
  [SerializeField]
  private List<PanelSelectable> _defaultSelectables = new();

  private static readonly Dictionary<MenuPanelTypes, string> PanelNames = new()
  {
    { MenuPanelTypes.Menu, "Menu" },
    { MenuPanelTypes.OptionsMenu, "OptionsMenu" },
    { MenuPanelTypes.AudioMenu, "AudioMenu" },
    { MenuPanelTypes.SaveMenu, "SaveMenu" },
    { MenuPanelTypes.LeaderboardMenu, "LeaderboardMenu" },
  };

  private readonly Dictionary<string, List<GameObject>> panels = new();
  private readonly Dictionary<MenuPanelTypes, GameObject> defaultSelectableMap = new();
  private readonly List<Button> currentButtons = new();
  private readonly Stack<MenuPanelTypes> panelHistory = new();

  private MenuPanelTypes _currentPanel = MenuPanelTypes.None;
  private const string FallbackLevel = "Fase0";

  // Painel que está aguardando suas animações de entrada terminarem
  // antes de poder selecionar algo. Enquanto isso for != None,
  // nenhuma seleção "prematura" deve ocorrer para esse painel.
  private MenuPanelTypes _pendingAnimationPanel = MenuPanelTypes.None;

  private EventSystem _eventSystem;
  private int animationsRemaining;
  private bool _loadingGame;

  private void Awake()
  {
    _eventSystem = EventSystem.current;

    Time.timeScale = 1f;
    Cursor.lockState = CursorLockMode.None;
    Cursor.visible = true;

    BuildPanelMap();
    BuildDefaultSelectableMap();
  }

  #region Start / Update

  private void Start()
  {
    InitMenu();
    UpdateContinueButton();
  }

  private void Update()
  {
    if (_loadingGame)
      return;

    if (BackPressed())
    {
      HandleBack();
      return;
    }

    if (EventSystem.current.currentSelectedGameObject != null)
      return;

    // Enquanto um painel está aguardando o fim de suas animações,
    // não force nenhuma seleção via input — isso é feito só quando
    // NotifyAnimationsFinished confirmar que a transição acabou.
    if (_pendingAnimationPanel != MenuPanelTypes.None)
      return;

    Gamepad gamepad = Gamepad.current;
    if (
      gamepad != null
      && (gamepad.dpad.ReadValue() != Vector2.zero || gamepad.leftStick.ReadValue() != Vector2.zero)
    )
    {
      SelectFirstButton();
    }

    if (Keyboard.current.anyKey.wasPressedThisFrame)
    {
      SelectFirstButton();
    }

#if UNITY_EDITOR
    if (Keyboard.current.f12Key.wasPressedThisFrame)
    {
      DataDirector.Instance.ClearGameData();
    }
#endif
  }

  private void SelectFirstButton()
  {
    SelectDefaultOrFirstButton(_currentPanel);
  }

  /// <summary>
  /// Seleciona o objeto configurado como padrão para o painel informado.
  /// Se não houver um objeto padrão válido (nulo, inativo ou não interagível),
  /// cai no comportamento antigo de fallback (botão "Novo Jogo" no Menu, ou
  /// o primeiro botão ativo/interagível da lista).
  /// </summary>
  private void SelectDefaultOrFirstButton(MenuPanelTypes panel)
  {
    // O SaveMenu deve iniciar diretamente em uma fase.
    if (panel == MenuPanelTypes.SaveMenu)
    {
      // Primeiro tenta utilizar o objeto configurado no Inspector.
      if (defaultSelectableMap.TryGetValue(panel, out var defaultObj)
          && IsValidPhaseSelection(defaultObj))
      {
        SelectGameObject(defaultObj);
        return;
      }

      // Se o padrão não for um botão de fase,
      // procura automaticamente a primeira fase válida.
      foreach (Button btn in currentButtons)
      {
        if (btn == null || !btn.interactable)
          continue;

        if (IsValidPhaseSelection(btn.gameObject))
        {
          SelectGameObject(btn.gameObject);
          return;
        }
      }

      Debug.LogWarning(
          "[MenuDirector] Nenhum botão de seleção de fase encontrado!"
      );

      return;
    }

    // Comportamento normal dos demais painéis.
    if (defaultSelectableMap.TryGetValue(panel, out var defaultButton)
        && defaultButton != null
        && defaultButton.activeInHierarchy)
    {
      Button button = defaultButton.GetComponent<Button>();

      if (button == null || button.interactable)
      {
        SelectGameObject(defaultButton);
        return;
      }
    }

    if (panel == MenuPanelTypes.Menu && _newGame != null)
    {
      Button button = _newGame.GetComponent<Button>();

      if (button != null
          && button.gameObject.activeInHierarchy
          && button.interactable)
      {
        SelectGameObject(button.gameObject);
        return;
      }
    }

    foreach (Button btn in currentButtons)
    {
      if (btn != null
          && btn.gameObject.activeInHierarchy
          && btn.interactable)
      {
        SelectGameObject(btn.gameObject);
        return;
      }
    }
  }


  private bool IsValidPhaseSelection(GameObject obj)
  {
    if (obj == null || !obj.activeInHierarchy)
      return false;

    Button button = obj.GetComponent<Button>();

    if (button == null || !button.interactable)
      return false;

    return obj.GetComponent<PandoraPhaseSelection>() != null
        || obj.GetComponentInParent<PandoraPhaseSelection>() != null;
  }

  private void SelectGameObject(GameObject obj)
  {
    EventSystem.current.SetSelectedGameObject(obj);
    Canvas.ForceUpdateCanvases();
  }

  private bool BackPressed()
  {
    bool keyboard = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
    bool gamepad = Gamepad.current != null && Gamepad.current.buttonEast.wasPressedThisFrame;

    return keyboard || gamepad;
  }

  private void HandleBack()
  {
    if (!MenuSelectable.CanSelect)
      return;

    if (_pendingAnimationPanel != MenuPanelTypes.None)
      return;

    GoBack();
  }

  public void GoBack()
  {
    if (panelHistory.Count == 0)
      return;

    SwitchPanel(_currentPanel, panelHistory.Pop());
  }

  private void InitMenu()
  {
    ShowPanel(MenuPanelTypes.Menu);
  }

  public void UpdateContinueButton()
  {
    if (_continueButton == null)
      return;

    bool checkpoint = DataDirector.Instance.AnySlotHasCheckpoint(out _);
    bool completed = DataDirector.Instance.AnySlotCompleted();

    Debug.Log($"Checkpoint: {checkpoint}");
    Debug.Log($"Completed : {completed}");

    _continueButton.SetActive(checkpoint || completed);
  }

  #endregion

  #region Panel Discovery

  private void BuildPanelMap()
  {
    panels.Clear();

    CollectPanelsRecursive(canvasRoot);
  }

  private void CollectPanelsRecursive(Transform parent)
  {
    foreach (Transform child in parent)
    {
      if (!panels.TryGetValue(child.name, out var list))
      {
        list = new List<GameObject>();
        panels[child.name] = list;
      }

      list.Add(child.gameObject);
      CollectPanelsRecursive(child);
    }
  }

  private void BuildDefaultSelectableMap()
  {
    defaultSelectableMap.Clear();

    foreach (var entry in _defaultSelectables)
    {
      if (entry.selectable != null)
        defaultSelectableMap[entry.panel] = entry.selectable;
    }
  }

  #endregion

  #region Panel API

  private bool TryGetPanelRoots(MenuPanelTypes panel, out List<GameObject> roots)
  {
    roots = null;
    return PanelNames.TryGetValue(panel, out var panelName)
      && panels.TryGetValue(panelName, out roots);
  }

  private void ShowPanel(MenuPanelTypes panel)
  {
    Debug.Log("SHOW PANEL -> " + panel);

    bool isMainMenu = panel == MenuPanelTypes.Menu;

    if (isMainMenu)
    {
      _eventSystem.sendNavigationEvents = false;
      MenuSelectable.CanSelect = false;
      MenuSelectionCursor.Instance.Hide();
    }

    if (!TryGetPanelRoots(panel, out var roots))
      return;

    _currentPanel = panel;
    currentButtons.Clear();
    animationsRemaining = 0;
    _pendingAnimationPanel = MenuPanelTypes.None;

    EventSystem.current.SetSelectedGameObject(null);

    foreach (var root in roots)
    {
      root.SetActive(true);
      root.transform.localScale = Vector3.one;

      foreach (Button btn in root.GetComponentsInChildren<Button>(true))
      {
        btn.interactable = true;
        currentButtons.Add(btn);
      }

      animationsRemaining += root.GetComponentsInChildren<MenuButtonSlide>(false).Length;
    }

    Canvas.ForceUpdateCanvases();

    if (animationsRemaining > 0)
    {
      // Este painel tem animação de entrada (MenuButtonSlide). A seleção
      // só deve acontecer quando a transição estiver 100% completa —
      // isso é feito em NotifyAnimationsFinished, nunca aqui.
      _pendingAnimationPanel = panel;
    }
    else if (panel == MenuPanelTypes.Menu)
    {
      SelectDefaultOrFirstButton(panel);
    }
    else
    {
      // Sem animação de entrada: a transição já está completa agora,
      // então pode selecionar imediatamente.
      FinishGenericPanelSelection(panel);

    }

    MenuPreview.Instance.gameObject.SetActive(false);
  }

  private void LockCurrentPanel()
  {
    EventSystem.current.SetSelectedGameObject(null);
    _eventSystem.sendNavigationEvents = false;

    foreach (Button btn in currentButtons)
    {
      if (btn != null)
        btn.interactable = false;
    }

    if (TryGetPanelRoots(_currentPanel, out var roots))
    {
      foreach (var root in roots)
        root.SetActive(false);
    }
  }

  private void HidePanel(MenuPanelTypes panel, System.Action onComplete = null)
  {
    if (!TryGetPanelRoots(panel, out var roots))
    {
      onComplete?.Invoke();
      return;
    }

    EventSystem.current.SetSelectedGameObject(null);

    int remaining = roots.Count;

    foreach (var root in roots)
    {
      root.transform.DOKill();
      root.transform.DOScale(Vector3.zero, .25f)
        .SetLink(root)
        .OnComplete(() =>
        {
          if (root != null)
            root.SetActive(false);

          if (--remaining <= 0)
            onComplete?.Invoke();
        });
    }
  }

  private void SwitchPanel(MenuPanelTypes from, MenuPanelTypes to)
  {
    if (_loadingGame)
      return;

    StartCoroutine(PlaySelectionFeedback(from, to));
  }

  public void OpenPanel(MenuPanelTypes next)
  {
    if (_loadingGame)
      return;

    panelHistory.Push(_currentPanel);
    SwitchPanel(_currentPanel, next);
  }

  #endregion

  #region Scene / App Control

  public void EnterOptions()
  {
    OpenPanel(MenuPanelTypes.OptionsMenu);
  }

  public void ContinueGame()
  {
    DOTween.KillAll();

    DataDirector data = DataDirector.Instance;
    string level;

    if (data.TryGetContinueSlot(out int checkpointSlot))
    {
      data.SetCurrentSlot(checkpointSlot);
      level = data.GetLastLevelName(checkpointSlot);
    }
    else if (data.TryGetCompletedSlot(out int completedSlot))
    {
      data.SetCurrentSlot(completedSlot);
      StartNewGamePlus(completedSlot);
      return;
    }
    else
    {
      level = data.GetLastLevelName(data.GetCurrentSlot());
    }

    level = ResolveLevelName(level);

    data.SaveHasSave(true);
    GameContext.ShowStageIntro = true;

    LockCurrentPanel();

    SceneManager.LoadScene(level);
  }

  public void EnterAudioOptions()
  {
    OpenPanel(MenuPanelTypes.AudioMenu);
  }

  public void EnterSaveMenu()
  {
    OpenPanel(MenuPanelTypes.SaveMenu);
  }

  public void EnterLeaderboardMenu()
  {
    OpenPanel(MenuPanelTypes.LeaderboardMenu);
  }

  public void QuitGame()
  {
    Application.Quit();
#if UNITY_EDITOR
    Debug.Log("[MenuDirector] Quitted Game");
#endif
  }

  public void StartNewGamePlus(int slot)
  {
    if (_loadingGame)
      return;

    StartCoroutine(PlayNewGamePlusSequence(slot));
  }

  private IEnumerator PlayNewGamePlusSequence(int slot)
  {
    _loadingGame = true;

    GameObject selectedObject =
        EventSystem.current.currentSelectedGameObject;

    PandoraPhaseSelection phaseSelection = null;

    if (selectedObject != null)
    {
      phaseSelection =
          selectedObject.GetComponent<PandoraPhaseSelection>();

      if (phaseSelection == null)
      {
        phaseSelection =
            selectedObject.GetComponentInParent<PandoraPhaseSelection>();
      }
    }

    // Inicia o gradiente e as estrelas.
    if (phaseSelection != null)
    {
      phaseSelection.ShowGradiente();

      yield return new WaitForSecondsRealtime(
          phaseSelection.GetBlinkStartDelay()
      );
    }

    // Inicia a piscada da Pandora.
    if (PandoraNavigationIndicator.Instance != null)
    {
      PandoraNavigationIndicator.Instance.BlinkOnConfirm();

      yield return new WaitForSecondsRealtime(
          phaseSelection != null
              ? phaseSelection.GetBlinkDuration()
              : 1f
      );
    }

    // Atraso extra antes de carregar a fase.
    yield return new WaitForSecondsRealtime(_sceneLoadDelay);

    // Prepara os dados antes de carregar a fase.
    DataDirector.Instance.SaveHasSave(false);
    GameContext.ShowStageIntro = true;

    if (TryGetPanelRoots(MenuPanelTypes.SaveMenu, out var roots))
    {
      foreach (var root in roots)
        root.SetActive(false);
    }

    // Carrega a fase.
    SceneManager.LoadScene(FallbackLevel);
  }


  private void OnDestroy()
  {
    foreach (var panel in panels)
    {
      foreach (var obj in panel.Value)
      {
        if (obj != null)
          obj.transform.DOKill();
      }
    }
  }

  public void ForceSelection()
  {
    Debug.Log("FORCE SELECTION");

    EventSystem.current.SetSelectedGameObject(_newGame);

    SelectFirstButton();

    GameObject selected = EventSystem.current.currentSelectedGameObject;

    Debug.Log("Selected = " + (selected == null ? "NULL" : selected.name));

    if (selected == null)
      return;

    Button btn = selected.GetComponent<Button>();

    if (btn != null)
    {
      Debug.Log("SHOW CURSOR");
      MenuSelectionCursor.Instance.ShowAfterAnimation(btn);
    }

    MenuSelectable selectable = selected.GetComponent<MenuSelectable>();

    if (selectable != null)
      selectable.ForcePreview();
  }

  /// <summary>
  /// Versão genérica de ForceSelection para painéis que não são o Menu
  /// principal: seleciona o objeto padrão (ou fallback) do painel e
  /// posiciona o cursor de seleção sobre ele, sem depender de campos
  /// específicos do Menu (como _newGame) ou do MenuPreview.
  /// </summary>
  private void FinishGenericPanelSelection(MenuPanelTypes panel)
  {
    Canvas.ForceUpdateCanvases();

    SelectDefaultOrFirstButton(panel);

    GameObject selected =
        EventSystem.current.currentSelectedGameObject;

    if (panel == MenuPanelTypes.SaveMenu && selected != null)
    {
      PandoraPhaseSelection phaseSelection =
        selected.GetComponent<PandoraPhaseSelection>();

      if (phaseSelection == null)
        phaseSelection =
          selected.GetComponentInParent<PandoraPhaseSelection>();


      phaseSelection?.UpdatePandoraPosition();
    }

    if (selected != null)
    {
      Button btn = selected.GetComponent<Button>();

      if (btn != null &&
          MenuSelectionCursor.Instance != null)
      {
        MenuSelectionCursor.Instance.ShowAfterAnimation(btn);
      }

      MenuSelectable selectable =
          selected.GetComponent<MenuSelectable>();

      if (selectable != null)
        selectable.ForcePreview();
    }

  }

  public void NotifyAnimationsFinished()
  {
    animationsRemaining--;

    Debug.Log("Animations Remaining = " + animationsRemaining);

    if (animationsRemaining > 0)
      return;

    Debug.Log("TODAS TERMINARAM");

    MenuPanelTypes finishedPanel = _pendingAnimationPanel;
    _pendingAnimationPanel = MenuPanelTypes.None;

    MenuSelectable.CanSelect = true;

    MenuSelectable[] buttons = FindObjectsByType<MenuSelectable>(FindObjectsSortMode.None);

    foreach (var b in buttons)
      b.MostrarSprite();

    EnableNavigation();

    if (finishedPanel == MenuPanelTypes.Menu)
    {
      MenuPreview.Instance.gameObject.SetActive(true);
      ForceSelection();
    }
    else if (finishedPanel != MenuPanelTypes.None)
    {
      FinishGenericPanelSelection(finishedPanel);
    }
  }

  public void EnableNavigation()
  {
    _eventSystem.sendNavigationEvents = true;
  }

  private IEnumerator PlaySelectionFeedback(MenuPanelTypes from, MenuPanelTypes to)
  {
    if (
      MenuSelectionCursor.Instance != null
      && MenuSelectionCursor.Instance.gameObject.activeInHierarchy
    )
    {
      MenuSelectionCursor.Instance.SetPressed(selectedPressedDuration);
    }

    yield return new WaitForSecondsRealtime(selectedPressedDuration);

    bool finished = false;

    HidePanel(
      from,
      () =>
      {
        finished = true;
      }
    );

    yield return new WaitUntil(() => finished);

    ShowPanel(to);
  }


  #endregion

  private string ResolveLevelName(string level)
  {
    if (!string.IsNullOrWhiteSpace(level) && Application.CanStreamedLevelBeLoaded(level))
      return level;

    Debug.LogWarning($"[MenuDirector] Fase inválida ou ausente no save: '{level}'. Usando {FallbackLevel}.");
    return FallbackLevel;
  }
}
