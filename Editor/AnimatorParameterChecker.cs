using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using System.Collections.Generic;
using System.Linq;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace Mitsuki.Tools
{
    public class ParameterChecker : EditorWindow
    {
        public enum CheckMode
        {
            GameObject_Controller,
            Controller_ExParams,
            Menu_ExParams
        }
        
        public enum SortOrder
        {
            Alphabetical,
            LeftSide,
            RightSide
        }

        public class ParameterInfo
        {
            public string Name;
            public string TypeName;
            public Object Source;
            public bool IsFound;
            public bool IsMA;
            public int Order;
            public string SourcePath;
        }

        public bool showHints = true;
        private GameObject targetAvatar;
        private RuntimeAnimatorController targetController;
        private VRCExpressionParameters targetExParams;
        private VRCExpressionsMenu targetMenu;
        private MonoBehaviour targetMAParams;
        private MonoBehaviour targetMAMenuInstaller;
        private Vector2 scrollPosition;
        private CheckMode currentMode = CheckMode.GameObject_Controller;
        private bool useMA = false;
        private bool useMAMenu = false;
        private Dictionary<string, ParameterInfo> leftData = new Dictionary<string, ParameterInfo>();
        private Dictionary<string, ParameterInfo> rightData = new Dictionary<string, ParameterInfo>();
        private List<string> allKeys = new List<string>();
        private HashSet<string> ignoredParameters = new HashSet<string>();
        private SortOrder sortOrder = SortOrder.LeftSide;
        private string errorMessage;
        private bool hasChecked = false;
        private string searchText = "";
        


        [MenuItem("Tools/Mitsuki/Animator Parameter Checker")]
        public static void ShowWindow()
        {
            GetWindow<ParameterChecker>("Param Checker");
        }
        private void HintBox(string message, MessageType type)
        {
            
            if (showHints)
            {
                EditorGUILayout.HelpBox(message, type);
            }
        }
        private void OnGUI()
        {
            GUILayout.Label("Parameter Checker", EditorStyles.boldLabel);
            EditorGUILayout.Space(5);

            EditorGUI.BeginChangeCheck();
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            showHints = GUILayout.Toggle(showHints, "ヒント表示", EditorStyles.miniButton, GUILayout.Width(70));
            GUILayout.EndHorizontal();
            
            // 1. Avatar Slot (Top)
            targetAvatar = (GameObject)EditorGUILayout.ObjectField("GameObject", targetAvatar, typeof(GameObject), true);
            
            // Auto-fill assets on avatar change
            if (EditorGUI.EndChangeCheck())
            {
                AutoFillFromAvatar();
                CheckParameters();
            }

            EditorGUILayout.Space(5);

            // 2. Mode Selection
            GUILayout.BeginHorizontal();
            GUILayout.Label("比較モード:", GUILayout.Width(70));
            string[] tabs = new string[] { 
                "ObjectとController比較", 
                "ControllerとExParams比較", 
                "MenuとExParams比較" 
            };
            var newMode = (CheckMode)GUILayout.Toolbar((int)currentMode, tabs);
            if (newMode != currentMode)
            {
                currentMode = newMode;
                CheckParameters();
            }
            GUILayout.EndHorizontal();
            HintBox("ObjectとControllerを比較する際は、選択中のGameObjectで使用されているContactやPhysBoneのパラメーターと、Animation Controllerで使用されているパラメーターを比較します\nControllerとExParamsを比較する際は、Animation Controllerで使用されているパラメーターと、VRC Expression Parameters(もしくはMA Parameters)で使用されているパラメーターを比較します\nMenuとExParamsを比較する際は、VRC Expression Menu（またはMA Menu Installer）で使用されているパラメーターと、VRC Expression Parameters（またはMA Parameters）で使用されているパラメーターを比較します", MessageType.Info);
            EditorGUILayout.Space(5);

            // 3. Asset Slots (Auto-filled but editable)
            EditorGUI.BeginChangeCheck();
            
            // Controller with layer buttons
            GUILayout.BeginHorizontal();
            targetController = (RuntimeAnimatorController)EditorGUILayout.ObjectField("Controller", targetController, typeof(RuntimeAnimatorController), false);
            GUILayout.EndHorizontal();
            
            // Controller Layer Quick Select
            if (targetAvatar != null)
            {
                void LayerButton(string label, int index, float width, VRCAvatarDescriptor desc)
                {
                    if (desc.baseAnimationLayers.Length <= index) return;
                
                    var layer = desc.baseAnimationLayers[index];
                    var controller = layer.animatorController;
                
                    bool hasController = controller != null;
                    bool isSelected = targetController == controller;
                
                    var prevEnabled = GUI.enabled;
                    var prevColor = GUI.backgroundColor;
                
                    GUI.enabled = hasController;
                
                    if (isSelected)
                        GUI.backgroundColor = new Color(0.4f, 0.85f, 0.4f);
                
                    if (GUILayout.Button(label, GUILayout.Width(width)))
                        targetController = controller;
                
                    GUI.backgroundColor = prevColor;
                    GUI.enabled = prevEnabled;
                }
                if (targetAvatar != null)
                {
                    var desc = targetAvatar.GetComponent<VRCAvatarDescriptor>();
                    if (desc != null && desc.baseAnimationLayers != null)
                    {
                        GUILayout.BeginHorizontal();
                        GUILayout.Space(EditorGUIUtility.labelWidth);
                
                        LayerButton("FX", 4, 40, desc);
                        LayerButton("Action", 3, 50, desc);
                        LayerButton("Gesture", 2, 60, desc);
                        LayerButton("Additive", 1, 60, desc);
                
                        GUILayout.EndHorizontal();
                    }
                }
            }
            
            // ExParams / MA Toggle 
            HintBox("GameObject に VRC Avatar Descriptor があるときは FX,Action,Gesture,Additive のレイヤー切り替えができます\n選択しているレイヤーは緑色に、選択できないレイヤーは灰色になり選択できなくなります\nAnimator がある場合は自動選択されます。MAなどで Animation controller が複数個設定されている場合は一つづつ選択して確認してください", MessageType.Info);            
            GUILayout.BeginHorizontal();
            // Toggle Button
            if (GUILayout.Button(useMA ? "Params: MA" : "Params: Standard", GUILayout.Width(150)))
            {
                useMA = !useMA;
                if (useMA && targetMAParams == null && targetAvatar != null)
                    targetMAParams = FindMAComponent(targetAvatar, "ModularAvatarParameters");
                CheckParameters();
            }

            // Slot
            if (useMA)
            {
                 GameObject maObj = targetMAParams != null ? targetMAParams.gameObject : null;
                 GameObject newMAObj = (GameObject)EditorGUILayout.ObjectField(maObj, typeof(GameObject), true);
                 
                 if (newMAObj != maObj)
                 {
                     if (newMAObj != null)
                     {
                         var comp = newMAObj.GetComponents<MonoBehaviour>()
                             .FirstOrDefault(c => c != null && c.GetType().Name == "ModularAvatarParameters");
                         targetMAParams = comp;
                     }
                     else
                     {
                         targetMAParams = null;
                     }
                     CheckParameters();
                 }
            }
            else
            {
                 targetExParams = (VRCExpressionParameters)EditorGUILayout.ObjectField(targetExParams, typeof(VRCExpressionParameters), false);
            }
            
            GUILayout.EndHorizontal();

            // Menu / MA Menu Toggle Area
            GUILayout.BeginHorizontal();
            
            // Toggle Button
            if (GUILayout.Button(useMAMenu ? "Menu: MA" : "Menu: Standard", GUILayout.Width(150)))
            {
                useMAMenu = !useMAMenu;
                if (useMAMenu && targetMAMenuInstaller == null && targetAvatar != null)
                    targetMAMenuInstaller = FindMAComponent(targetAvatar, "ModularAvatarMenuInstaller");
                CheckParameters();
            }

            // Slot
            if (useMAMenu)
            {
                 GameObject maMenuObj = targetMAMenuInstaller != null ? targetMAMenuInstaller.gameObject : null;
                 GameObject newMAMenuObj = (GameObject)EditorGUILayout.ObjectField(maMenuObj, typeof(GameObject), true);
                 
                 if (newMAMenuObj != maMenuObj)
                 {
                     if (newMAMenuObj != null)
                     {
                         var comp = newMAMenuObj.GetComponents<MonoBehaviour>()
                             .FirstOrDefault(c => c != null && c.GetType().Name == "ModularAvatarMenuInstaller");
                         targetMAMenuInstaller = comp;
                     }
                     else
                     {
                         targetMAMenuInstaller = null;
                     }
                     CheckParameters();
                 }
            }
            else
            {
                 targetMenu = (VRCExpressionsMenu)EditorGUILayout.ObjectField(targetMenu, typeof(VRCExpressionsMenu), false);
            }
            
            GUILayout.EndHorizontal();
            HintBox("Params,Menu が Standard のときは VRC ExPression のパラメーターが表示されます\nMA のときは Modular Avatar のパラメーターが表示されます", MessageType.Info);


            if (EditorGUI.EndChangeCheck())
            {
                CheckParameters();
            }
            
            if (GUILayout.Button("再読み込み"))
            {
                CheckParameters();
            }

            // Validations/Messages
            if (!string.IsNullOrEmpty(errorMessage))
            {
                EditorGUILayout.HelpBox(errorMessage, MessageType.Warning);
            }

            EditorGUILayout.Space();
            
            // Results
            DrawResults();
        }

        private void DrawResults()
        {
            if (!hasChecked) return;
            
            // Sort Order Selection
            GUILayout.BeginHorizontal();
            GUILayout.Label("並び順:", GUILayout.Width(50));
            
            string leftName = GetSortOrderLeftName();
            string rightName = GetSortOrderRightName();
            
            if (GUILayout.Toggle(sortOrder == SortOrder.Alphabetical, "アルファベット順", EditorStyles.miniButtonLeft, GUILayout.Width(100)))
            {
                if (sortOrder != SortOrder.Alphabetical) { sortOrder = SortOrder.Alphabetical; SortParameters(); }
            }
            if (GUILayout.Toggle(sortOrder == SortOrder.LeftSide, leftName + "順", EditorStyles.miniButtonMid, GUILayout.Width(110)))
            {
                if (sortOrder != SortOrder.LeftSide) { sortOrder = SortOrder.LeftSide; SortParameters(); }
            }
            if (GUILayout.Toggle(sortOrder == SortOrder.RightSide, rightName + "順", EditorStyles.miniButtonRight, GUILayout.Width(110)))
            {
                if (sortOrder != SortOrder.RightSide) { sortOrder = SortOrder.RightSide; SortParameters(); }
            }
            
            GUILayout.EndHorizontal();
            EditorGUILayout.Space(3);
            
            // Visual Legend
            HintBox("テキストが赤色でも灰色でもない場合は、比較対象のどちらにもそのパラメーターが存在することを示します\nテキストが赤色（Missing!）になっている場合は、そのパラメーターが比較対象に存在しないことを示しているため、パラメーターの追加が必要になります\nテキストが灰色（チェック済み）の場合は、そのパラメーターが比較対象に存在しなくても赤く表示されないようになります\nModular Avatar のパラメーターは水色で表示され、名前の最初に[MA]が表示されます\n[追加]ボタンを押すとそのパラメーターが追加されます", MessageType.Info);
            GUILayout.BeginHorizontal(EditorStyles.toolbar);
            var searchStyle = GUI.skin.FindStyle("ToolbarSeachTextField") ?? GUI.skin.FindStyle("ToolbarSearchTextField") ?? EditorStyles.textField;
            var cancelStyle = GUI.skin.FindStyle("ToolbarSeachCancelButton") ?? GUI.skin.FindStyle("ToolbarSearchCancelButton") ?? EditorStyles.miniButton;

            searchText = GUILayout.TextField(searchText, searchStyle);
            if (GUILayout.Button("", cancelStyle))
            {
                searchText = "";
                GUI.FocusControl(null);
            }
            GUILayout.EndHorizontal();
            EditorGUILayout.Space(3);

            string leftLabel = "", rightLabel = "";
            switch (currentMode)
            {
                case CheckMode.GameObject_Controller:
                    leftLabel = "GameObject内のパラメーター";
                    rightLabel = "Controllerのパラメーター";
                    break;
                case CheckMode.Controller_ExParams:
                    leftLabel = "Controllerのパラメーター";
                    rightLabel = useMA ? "ExParams (MA)のパラメーター" : "ExParamsのパラメーター";
                    break;
                case CheckMode.Menu_ExParams:
                    leftLabel = "Menuのパラメーター";
                    rightLabel = useMA ? "ExParams (MA)のパラメーター" : "ExParamsのパラメーター";
                    break;
            }

            // Headers
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(leftLabel, EditorStyles.boldLabel, GUILayout.Width(position.width / 2 - 25));
            GUILayout.Label(rightLabel, EditorStyles.boldLabel, GUILayout.Width(position.width / 2 - 25));
            EditorGUILayout.EndHorizontal();

            scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);

            System.Action pendingAction = null;
            int index = 0;
            GameObject lastGroupSource = null;

            foreach (var key in allKeys)
            {
                if (!string.IsNullOrEmpty(searchText))
                {
                    if (key.IndexOf(searchText, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                }

                leftData.TryGetValue(key, out ParameterInfo leftInfo);
                rightData.TryGetValue(key, out ParameterInfo rightInfo);

                // Hierarchy Header Logic
                if (currentMode == CheckMode.GameObject_Controller && sortOrder == SortOrder.LeftSide)
                {
                    GameObject currentSource = leftInfo?.Source as GameObject;
                    if (currentSource != null && currentSource != lastGroupSource)
                    {
                        EditorGUILayout.Space(5);
                        GUIStyle headerStyle = new GUIStyle(EditorStyles.boldLabel);
                        headerStyle.normal.textColor = EditorGUIUtility.isProSkin ? new Color(0.7f, 0.9f, 1f) : new Color(0.1f, 0.3f, 0.5f);
                        
                        string path = leftInfo.SourcePath;
                        if (GUILayout.Button($"[{path}]", headerStyle))
                        {
                            EditorGUIUtility.PingObject(currentSource);
                            Selection.activeObject = currentSource;
                        }
                        lastGroupSource = currentSource;
                    }
                }
                
                // Alternating background
                Rect rowRect = EditorGUILayout.BeginHorizontal();
                if (index % 2 == 0)
                {
                    EditorGUI.DrawRect(rowRect, new Color(0.5f, 0.5f, 0.5f, 0.1f));
                }
                
                bool isIgnored = ignoredParameters.Contains(key);
                bool leftExists = leftInfo != null;
                bool rightExists = rightInfo != null;

                // Shared Ignore Toggle
                bool newIgnored = EditorGUILayout.Toggle(isIgnored, GUILayout.Width(20));
                if (newIgnored != isIgnored)
                {
                    if (newIgnored) ignoredParameters.Add(key);
                    else ignoredParameters.Remove(key);
                    isIgnored = newIgnored;
                }

                // Left Column
                DrawCell(leftInfo, rightInfo, key, leftExists, rightExists, isIgnored, true, (k, t, l) => pendingAction = () => AddParameter(k, t, l));
                
                // Right Column
                DrawCell(rightInfo, leftInfo, key, rightExists, leftExists, isIgnored, false, (k, t, l) => pendingAction = () => AddParameter(k, t, l));

                EditorGUILayout.EndHorizontal();
                index++;
            }
            
            if (allKeys.Count == 0)
            {
                GUILayout.Label("パラメーターなし");
            }

            EditorGUILayout.EndScrollView();

            if (pendingAction != null)
            {
                pendingAction();
            }
        }

        private void DrawCell(ParameterInfo info, ParameterInfo otherInfo, string key, bool exists, bool otherExists, bool isIgnored, bool isLeft, System.Action<string, string, bool> onAdd)
        {
            float totalWidth = (position.width / 2) - 35;
            float typeWidth = 70; // Fixed width for type
            float nameWidth = totalWidth - typeWidth;

            GUILayout.BeginHorizontal(GUILayout.Width(totalWidth));

            if (exists)
            {
                // Name (Clickable)
                string displayName = info.Name;
                if (info.IsMA) displayName = "[MA] " + displayName;
                
                // Hierarchy Prefix
                if (currentMode == CheckMode.GameObject_Controller && sortOrder == SortOrder.LeftSide && info.Source is GameObject)
                {
                    displayName = "  ∟ " + displayName;
                }
                
                Color oldColor = GUI.contentColor;
                if (info.IsMA) GUI.contentColor = Color.cyan; // Blue text for visibility

                if (GUILayout.Button(displayName, EditorStyles.label, GUILayout.Width(nameWidth)))
                {
                    if (info.Source != null)
                    {
                        EditorGUIUtility.PingObject(info.Source);
                        Selection.activeObject = info.Source;
                    }
                }
                GUI.contentColor = oldColor;
                
                // Type (Right aligned)
                GUIStyle typeStyle = new GUIStyle(EditorStyles.label);
                typeStyle.alignment = TextAnchor.MiddleRight;
                typeStyle.normal.textColor = Color.gray;
                typeStyle.fontSize = 10;
                GUILayout.Label(info.TypeName, typeStyle, GUILayout.Width(typeWidth));
            }
            else
            {
                // Missing
                if (otherExists && !isIgnored)
                {
                    bool writable = IsWritable(isLeft);
                    float labelWidth = writable ? (totalWidth - 45) : totalWidth;

                    GUIStyle redStyle = new GUIStyle(EditorStyles.label);
                    redStyle.normal.textColor = Color.red;
                    
                    GUILayout.Label($"{key} (Missing)", redStyle, GUILayout.Width(labelWidth));

                    if (writable)
                    {
                        if (GUILayout.Button("追加", GUILayout.Width(40)))
                        {
                            onAdd(key, otherInfo?.TypeName ?? "Float", isLeft);
                        }
                    }
                }
                else
                {
                    GUIStyle greyStyle = new GUIStyle(EditorStyles.label);
                    greyStyle.normal.textColor = Color.gray;
                    GUILayout.Label(key, greyStyle, GUILayout.Width(totalWidth));
                }
            }
            GUILayout.EndHorizontal();
        }

        private bool IsWritable(bool isLeft)
        {
            if (isLeft)
            {
                // Left Side Writable? -> Adding to Left
                // Mode 0 (GO): No (User said cannot add to GO?)
                // Mode 1 (Ctrl): Yes (targetController)
                // Mode 2 (Menu): No
                return currentMode == CheckMode.Controller_ExParams && targetController != null;
            }
            else
            {
                // Right Side Writable? -> Adding to Right
                // Mode 0 (Ctrl): Yes (targetController)
                // Mode 1 (ExParams): Yes (targetExParams OR targetMAParams)
                // Mode 2 (ExParams): Yes (targetExParams OR targetMAParams)
                if (currentMode == CheckMode.GameObject_Controller && targetController != null) return true;
                if ((currentMode == CheckMode.Controller_ExParams || currentMode == CheckMode.Menu_ExParams))
                {
                    if (useMA && targetMAParams != null) return true;
                    if (!useMA && targetExParams != null) return true;
                }
                return false;
            }
        }

        private void AddParameter(string name, string typeName, bool isLeft)
        {
            // Determine Target
            if (isLeft)
            {
                // Must be Mode 1 (Ctrl) for left side
                 if (currentMode == CheckMode.Controller_ExParams) AddParameterToController(name, typeName);
            }
            else
            {
                // Right Side
                if (currentMode == CheckMode.GameObject_Controller) AddParameterToController(name, typeName);
                else 
                {
                    if (useMA) AddParameterToMA(name, typeName);
                    else AddParameterToExParams(name, typeName);
                }
            }
            CheckParameters(); // Refresh
        }

        private void AddParameterToController(string name, string typeName)
        {
            if (targetController == null) return;
            
            // Get actual AC
            AnimatorController ac = targetController as AnimatorController;
            if (ac == null && targetController is AnimatorOverrideController ov) ac = ov.runtimeAnimatorController as AnimatorController;
            
            if (ac != null)
            {
                AnimatorControllerParameterType type = AnimatorControllerParameterType.Float;
                if (typeName.Contains("Bool")) type = AnimatorControllerParameterType.Bool;
                else if (typeName.Contains("Int")) type = AnimatorControllerParameterType.Int;
                else if (typeName.Contains("Trigger")) type = AnimatorControllerParameterType.Trigger;
                
                ac.AddParameter(name, type);
                EditorUtility.SetDirty(ac);
                Debug.Log($"Added {name} ({type}) to Controller.");
            }
        }
        
        // === Helper Methods ===
        
        private void AutoFillFromAvatar()
        {
            if (targetAvatar != null)
            {
                var anim = targetAvatar.GetComponent<Animator>();
                var desc = targetAvatar.GetComponent<VRCAvatarDescriptor>();
                
                // Auto-fill FX controller as default
                if (desc != null && desc.baseAnimationLayers != null && desc.baseAnimationLayers.Length > 4)
                {
                    targetController = desc.baseAnimationLayers[4].animatorController; // FX layer
                    targetExParams = desc.expressionParameters;
                    targetMenu = desc.expressionsMenu;
                }
                else
                {
                    targetController = (anim != null) ? anim.runtimeAnimatorController : null;
                    targetExParams = null;
                    targetMenu = null;
                }
                
                // Auto-detect MA components
                targetMAParams = FindMAComponent(targetAvatar, "ModularAvatarParameters");
                targetMAMenuInstaller = FindMAComponent(targetAvatar, "ModularAvatarMenuInstaller");
                
                // Auto-mode: ExParams/Menu exists → Standard; Missing but MA exists → MA mode; Both missing → Standard (none)
                useMA = targetExParams == null && targetMAParams != null;
                useMAMenu = targetMenu == null && targetMAMenuInstaller != null;
            }
            else
            {
                targetController = null;
                targetExParams = null;
                targetMenu = null;
                targetMAParams = null;
                targetMAMenuInstaller = null;
            }
        }
        
        private MonoBehaviour FindMAComponent(GameObject avatar, string componentTypeName)
        {
            if (avatar == null) return null;
            return avatar.GetComponentsInChildren<MonoBehaviour>(true)
                .FirstOrDefault(c => c != null && c.GetType().Name == componentTypeName);
        }
        
        private void ScanMAParameterComponent(MonoBehaviour maComp, Dictionary<string, ParameterInfo> data, ref int order)
        {
            if (maComp == null) return;
            SerializedObject so = new SerializedObject(maComp);
            SerializedProperty arr = so.FindProperty("parameters");
            if (arr == null) return;
            
            for (int i = 0; i < arr.arraySize; i++)
            {
                var elem = arr.GetArrayElementAtIndex(i);
                string name = elem.FindPropertyRelative("nameOrPrefix")?.stringValue;
                if (string.IsNullOrEmpty(name)) name = elem.FindPropertyRelative("name")?.stringValue;
                if (string.IsNullOrEmpty(name)) continue;
                
                int typeEnum = elem.FindPropertyRelative("valueType")?.enumValueIndex ?? 0;
                string typeStr = GetMATypeName(typeEnum);
                SafeAdd(data, name, typeStr, maComp.gameObject, true, order++);
            }
        }
        
        // === Add Parameter Methods ===

        private void AddParameterToExParams(string name, string typeName)
        {
            if (targetExParams == null) return;
            
            VRCExpressionParameters.ValueType type = VRCExpressionParameters.ValueType.Float;
            if (typeName.Contains("Bool")) type = VRCExpressionParameters.ValueType.Bool;
            else if (typeName.Contains("Int")) type = VRCExpressionParameters.ValueType.Int;
            
            // Resize array and add
            var list = targetExParams.parameters.ToList();
            var newParam = new VRCExpressionParameters.Parameter();
            newParam.name = name;
            newParam.valueType = type;
            newParam.defaultValue = 0;
            newParam.saved = true;
            
            list.Add(newParam);
            targetExParams.parameters = list.ToArray();
            EditorUtility.SetDirty(targetExParams);
             Debug.Log($"Added {name} ({type}) to ExParams.");
        }

        private void AddParameterToMA(string name, string typeName)
        {
            if (targetMAParams == null)
            {
                Debug.LogWarning("Cannot add to MA Params: targetMAParams is null");
                return;
            }
            
            // Need to know MA enum values. Assuming:
            // 0: Int, 1: Float, 2: Bool  (This is common MA mapping)
            int typeVal = 1; // Float
            if (typeName.Contains("Bool")) typeVal = 2;
            else if (typeName.Contains("Int")) typeVal = 0;
            
            SerializedObject so = new SerializedObject(targetMAParams);
            SerializedProperty paramsProp = so.FindProperty("parameters");
            if (paramsProp != null)
            {
                int index = paramsProp.arraySize;
                paramsProp.InsertArrayElementAtIndex(index);
                SerializedProperty newElem = paramsProp.GetArrayElementAtIndex(index);
                
                if (newElem == null)
                {
                    Debug.LogError("Failed to create new element in MA parameters array");
                    return;
                }
                
                // Set fields with null checks
                SerializedProperty nameOrPrefixProp = newElem.FindPropertyRelative("nameOrPrefix");
                if (nameOrPrefixProp == null)
                {
                    // Try alternate field name
                    nameOrPrefixProp = newElem.FindPropertyRelative("name");
                }
                if (nameOrPrefixProp != null)
                {
                    nameOrPrefixProp.stringValue = name;
                }
                else
                {
                    Debug.LogWarning("Could not find name field in MA parameter");
                }
                
                SerializedProperty valueTypeProp = newElem.FindPropertyRelative("valueType");
                if (valueTypeProp != null)
                {
                    valueTypeProp.enumValueIndex = typeVal;
                }
                
                SerializedProperty defaultValueProp = newElem.FindPropertyRelative("defaultValue");
                if (defaultValueProp != null)
                {
                    defaultValueProp.floatValue = 0;
                }
                
                SerializedProperty savedProp = newElem.FindPropertyRelative("saved");
                if (savedProp != null)
                {
                    savedProp.boolValue = true;
                }
                
                so.ApplyModifiedProperties();
                Debug.Log($"Added {name} (MA Type {typeVal}) to MA Params.");
            }
            else
            {
                Debug.LogError("Could not find 'parameters' property in ModularAvatarParameters component");
            }
        }

        private void CheckParameters()
        {
            leftData.Clear();
            rightData.Clear();
            allKeys.Clear();
            errorMessage = null;
            hasChecked = true;

            // 1. Collect Data based on Mode
            switch (currentMode)
            {
                case CheckMode.GameObject_Controller:
                    CollectGameObject(leftData);
                    CollectController(rightData);
                    break;
                case CheckMode.Controller_ExParams:
                    CollectController(leftData);
                    CollectExParams(rightData);
                    break;
                case CheckMode.Menu_ExParams:
                    CollectMenu(leftData);
                    CollectExParams(rightData);
                    break;
            }

            // 2. Build Union Keys
            HashSet<string> keys = new HashSet<string>();
            foreach (var k in leftData.Keys) keys.Add(k);
            foreach (var k in rightData.Keys) keys.Add(k);
            allKeys = keys.ToList();
            
            // 3. Sort
            SortParameters();
        }
        
        private void SortParameters()
        {
            if (allKeys == null || allKeys.Count == 0) return;
            
            switch (sortOrder)
            {
                case SortOrder.Alphabetical:
                    // MA first, then Alphabetical
                    allKeys.Sort((a, b) => {
                        bool aMA = IsKeyMA(a);
                        bool bMA = IsKeyMA(b);
                        if (aMA && !bMA) return -1;
                        if (!aMA && bMA) return 1;
                        return string.Compare(a, b, System.StringComparison.Ordinal);
                    });
                    break;
                    
                case SortOrder.LeftSide:
                    // Sort by left side order
                    allKeys.Sort((a, b) => {
                        bool aInLeft = leftData.ContainsKey(a);
                        bool bInLeft = leftData.ContainsKey(b);
                        
                        // Items in left come before items not in left
                        if (aInLeft && !bInLeft) return -1;
                        if (!aInLeft && bInLeft) return 1;
                        
                        // Both in left: sort by order
                        if (aInLeft && bInLeft)
                        {
                            int orderA = leftData[a].Order;
                            int orderB = leftData[b].Order;
                            if (orderA != orderB) return orderA.CompareTo(orderB);
                        }
                        
                        // Both not in left or same order: alphabetical
                        return string.Compare(a, b, System.StringComparison.Ordinal);
                    });
                    break;
                    
                case SortOrder.RightSide:
                    // Sort by right side order
                    allKeys.Sort((a, b) => {
                        bool aInRight = rightData.ContainsKey(a);
                        bool bInRight = rightData.ContainsKey(b);
                        
                        // Items in right come before items not in right
                        if (aInRight && !bInRight) return -1;
                        if (!aInRight && bInRight) return 1;
                        
                        // Both in right: sort by order
                        if (aInRight && bInRight)
                        {
                            int orderA = rightData[a].Order;
                            int orderB = rightData[b].Order;
                            if (orderA != orderB) return orderA.CompareTo(orderB);
                        }
                        
                        // Both not in right or same order: alphabetical
                        return string.Compare(a, b, System.StringComparison.Ordinal);
                    });
                    break;
            }
        }
        
        private string GetSortOrderLeftName()
        {
            switch (currentMode)
            {
                case CheckMode.GameObject_Controller:
                    return "GameObject";
                case CheckMode.Controller_ExParams:
                    return "Controller";
                case CheckMode.Menu_ExParams:
                    return "Menu";
                default:
                    return "左";
            }
        }
        
        private string GetSortOrderRightName()
        {
            switch (currentMode)
            {
                case CheckMode.GameObject_Controller:
                    return "Controller";
                case CheckMode.Controller_ExParams:
                case CheckMode.Menu_ExParams:
                    return useMA ? "MA Params" : "ExParams";
                default:
                    return "右";
            }
        }

        private bool IsKeyMA(string key)
        {
            if (leftData.ContainsKey(key) && leftData[key].IsMA) return true;
            if (rightData.ContainsKey(key) && rightData[key].IsMA) return true;
            return false;
        }

        // --- Collection Helpers ---

        private void CollectGameObject(Dictionary<string, ParameterInfo> data)
        {
            if (targetAvatar == null) return;
            int order = 0;

            // Get all relevant components in hierarchy order
            var components = targetAvatar.GetComponentsInChildren<Component>(true);

            foreach (var comp in components)
            {
                if (comp is VRCContactReceiver r)
                {
                    if (string.IsNullOrEmpty(r.parameter)) continue;
                    string type = (r.receiverType.ToString() == "Proximity") ? "Float" : "Bool";
                    SafeAddWithSource(data, r.parameter, type, r.gameObject, false, order++, GetRelativePath(r.gameObject));
                }
                else if (comp is VRCPhysBone pb)
                {
                    if (string.IsNullOrEmpty(pb.parameter)) continue;
                    string p = pb.parameter;
                    // Use rootTransform if available for a more logical path
                    GameObject pathTarget = (pb.rootTransform != null) ? pb.rootTransform.gameObject : pb.gameObject;
                    string path = GetRelativePath(pathTarget);

                    SafeAddWithSource(data, $"{p}_Stretch", "Float", pb.gameObject, false, order++, path);
                    SafeAddWithSource(data, $"{p}_Angle", "Float", pb.gameObject, false, order++, path);
                    SafeAddWithSource(data, $"{p}_IsGrabbed", "Bool", pb.gameObject, false, order++, path);
                    SafeAddWithSource(data, $"{p}_IsPosed", "Bool", pb.gameObject, false, order++, path);
                }
            }
        }

        private string GetRelativePath(GameObject obj)
        {
            if (obj == null || targetAvatar == null) return "";
            if (obj == targetAvatar) return obj.name;
            
            string path = obj.name;
            Transform parent = obj.transform.parent;
            while (parent != null && parent != targetAvatar.transform)
            {
                path = parent.name + " > " + path;
                parent = parent.parent;
            }
            return path;
        }

        private void SafeAddWithSource(Dictionary<string, ParameterInfo> data, string name, string typeName, Object source, bool isMA, int order, string path)
        {
            if (!data.ContainsKey(name))
            {
                data[name] = new ParameterInfo { Name = name, TypeName = typeName, Source = source, IsMA = isMA, Order = order, SourcePath = path };
            }
        }
        
        private string GetMATypeName(int index)
        {
            // Modular Avatar ParameterType enum guess: 0=Int, 1=Float, 2=Bool
            // Actually it's just a label so fine.
            return "Param"; 
        }

        private void CollectController(Dictionary<string, ParameterInfo> data)
        {
            if (targetController == null) return;
            
            RuntimeAnimatorController rac = targetController;
            while (rac is AnimatorOverrideController ov) rac = ov.runtimeAnimatorController;
            
            if (rac is AnimatorController ac)
            {
                int order = 0;
                foreach (var p in ac.parameters)
                {
                    SafeAdd(data, p.name, p.type.ToString(), ac, false, order++);
                }
            }
        }

        private void CollectExParams(Dictionary<string, ParameterInfo> data)
        {
            if (useMA)
            {
                // MA Mode: Scan all MA Parameter components
                if (targetAvatar != null)
                {
                    int order = 0;
                    foreach (var comp in targetAvatar.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (comp != null && comp.GetType().Name == "ModularAvatarParameters")
                            ScanMAParameterComponent(comp, data, ref order);
                    }
                }
            }
            else
            {
                // Standard Mode: Only collect from ExParams Asset
                if (targetExParams != null)
                {
                    int order = 0;
                    foreach (var p in targetExParams.parameters)
                    {
                        if (!string.IsNullOrEmpty(p.name))
                            SafeAdd(data, p.name, p.valueType.ToString(), targetExParams, false, order++);
                    }
                }
            }
        }

        private void CollectMenu(Dictionary<string, ParameterInfo> data)
        {
            if (useMAMenu)
            {
                // MA Menu Mode: Only collect from MA Menu Installer and MA Menu Items
                if (targetMAMenuInstaller != null)
                {
                    SerializedObject so = new SerializedObject(targetMAMenuInstaller);
                    SerializedProperty menuProp = so.FindProperty("menuToAppend");
                    VRCExpressionsMenu menu = menuProp?.objectReferenceValue as VRCExpressionsMenu;
                    if (menu != null)
                    {
                        ScanMenu(menu, data, true);
                    }
                }
                
                // Also scan other MA Menu Installers and MA Menu Items on avatar
                if (targetAvatar != null)
                {
                    foreach (var comp in targetAvatar.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (comp == null) continue;
                        string typeName = comp.GetType().Name;

                        // MA Menu Installer (scan all)
                        if (typeName == "ModularAvatarMenuInstaller")
                        {
                            SerializedObject so = new SerializedObject(comp);
                            SerializedProperty menuProp = so.FindProperty("menuToAppend");
                            VRCExpressionsMenu menu = menuProp?.objectReferenceValue as VRCExpressionsMenu;
                            if (menu != null)
                            {
                                ScanMenu(menu, data, true);
                            }
                        }
                        // MA Menu Item
                        else if (typeName == "ModularAvatarMenuItem")
                        {
                            SerializedObject so = new SerializedObject(comp);
                            SerializedProperty ctrl = so.FindProperty("Control");
                            if (ctrl == null) ctrl = so.FindProperty("control");

                            if (ctrl != null)
                            {
                                SerializedProperty paramProp = ctrl.FindPropertyRelative("parameter");
                                string paramName = paramProp?.FindPropertyRelative("name")?.stringValue;
                                
                                SerializedProperty typeProp = ctrl.FindPropertyRelative("type");
                                int typeVal = typeProp?.enumValueIndex ?? 0;

                                if (!string.IsNullOrEmpty(paramName))
                                {
                                    string typeStr = "Param";
                                    if (typeVal == 0 || typeVal == 1) typeStr = "Bool/Int";
                                    if (typeVal == 4) typeStr = "Float";
                                    if (typeVal == 3) typeStr = "Vector(Float)";
                                    SafeAdd(data, paramName, typeStr, comp.gameObject, true);
                                }

                                // SubParameters
                                SerializedProperty subParams = ctrl.FindPropertyRelative("subParameters");
                                if (subParams != null && subParams.isArray)
                                {
                                    for (int k = 0; k < subParams.arraySize; k++)
                                    {
                                        SerializedProperty subP = subParams.GetArrayElementAtIndex(k);
                                        string subName = subP.FindPropertyRelative("name")?.stringValue;
                                        if (!string.IsNullOrEmpty(subName))
                                        {
                                            SafeAdd(data, subName, "Float", comp.gameObject, true);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                // Standard Menu Mode: Only collect from VRC Expression Menu
                if (targetMenu != null)
                {
                    ScanMenu(targetMenu, data);
                }
            }
        }

        private void ScanMenu(VRCExpressionsMenu menu, Dictionary<string, ParameterInfo> data, bool isMA = false)
        {
            if (menu == null) return;
            foreach (var c in menu.controls)
            {
                if (c.type == VRCExpressionsMenu.Control.ControlType.SubMenu)
                {
                    ScanMenu(c.subMenu, data, isMA);
                }
                else
                {
                    if (c.parameter != null && !string.IsNullOrEmpty(c.parameter.name))
                    {
                        // Control type implies parameter type roughly
                        string type = "Param";
                        if (c.type == VRCExpressionsMenu.Control.ControlType.Button || c.type == VRCExpressionsMenu.Control.ControlType.Toggle) type = "Bool/Int";
                        if (c.type == VRCExpressionsMenu.Control.ControlType.RadialPuppet) type = "Float";
                        if (c.type == VRCExpressionsMenu.Control.ControlType.TwoAxisPuppet) type = "Vector(Float)";
                        
                        SafeAdd(data, c.parameter.name, type, menu, isMA);
                    }
                    // SubParameters (for puppets)
                    if (c.subParameters != null && c.subParameters.Length > 0)
                    {
                        foreach (var sub in c.subParameters)
                        {
                            if (sub != null && !string.IsNullOrEmpty(sub.name))
                            {
                                SafeAdd(data, sub.name, "Float", menu, isMA);
                            }
                        }
                    }
                }
            }
        }

        private void SafeAdd(Dictionary<string, ParameterInfo> data, string name, string type, Object source, bool isMA = false, int order = 0)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (!data.ContainsKey(name))
            {
                data[name] = new ParameterInfo { Name = name, TypeName = type, Source = source, IsFound = true, IsMA = isMA, Order = order };
            }
            else
            {
                if (isMA) data[name].IsMA = true;
            }
        }
    
    }
}
