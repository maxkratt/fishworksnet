using System.Collections.Generic;
using FishNet.Transporting;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;

namespace Fishworks.NET.Editing
{
    /// <summary>
    /// The inspector of <see cref="FishworksTransport"/>. A status box heads it, tinted by state: while Steam support is compiled out it
    /// lists which check failed and offers to add Steamworks.NET, and while playing it names the server's and the client's connection
    /// state, with a Fake IP server's address and a button that copies it. Settings follow under Connection, Session and Identity, with
    /// Steam's timeouts and send settings in a collapsed Advanced section and the simulated network conditions last.
    /// </summary>
    /// <remarks>
    /// The readout is rebuilt only when the transport reports a state change or play mode changes, so nothing is read on a clock.
    /// </remarks>
    [CustomEditor(typeof(FishworksTransport))]
    [CanEditMultipleObjects]
    internal sealed class FishworksTransportEditor : UnityEditor.Editor
    {
        /// <summary>
        /// The transports this inspector subscribed to, held so the same instances are unsubscribed from.
        /// </summary>
        private readonly List<FishworksTransport> _subscribedTransports = new();
        /// <summary>
        /// The package request in flight, or <see langword="null"/> when none is.
        /// </summary>
        private AddRequest _addRequest;
        /// <summary>
        /// What the last package request came to, or an empty string when none has finished.
        /// </summary>
        private string _installResultText = string.Empty;
        /// <summary>
        /// True when the last package request failed, so <see cref="_installResultText"/> is drawn as an error.
        /// </summary>
        private bool _isInstallFailed;
        /// <summary>
        /// True when Git runs from the editor's path, which the Package Manager needs to add Steamworks.NET.
        /// </summary>
        /// <remarks>Only looked for while Steamworks.NET is not installed.</remarks>
        private bool _isGitFound;
        /// <summary>
        /// The installed Steamworks.NET version as drawn, or an empty string when it is not installed or cannot be read.
        /// </summary>
        private string _versionText = string.Empty;
        /// <summary>
        /// The status line's text, rebuilt when the transport's state or play mode changes.
        /// </summary>
        private string _statusText = string.Empty;
        /// <summary>
        /// The colour of the status line's dot and of the box's tint.
        /// </summary>
        private Color _statusColor = IdleColor;
        /// <summary>
        /// The fake address Steam granted the running server, or an empty string while it has none.
        /// </summary>
        private string _fakeAddress = string.Empty;
        /// <summary>
        /// The assembly definition of a Steamworks.NET copy under <c>Assets</c>, or an empty string when there is none or the package is
        /// installed.
        /// </summary>
        private string _assetsCopyPath = string.Empty;
        /// <summary>
        /// True while the inspected transport runs a Fake IP server, which is when the fake address row is drawn.
        /// </summary>
        private bool _isFakeIpServerRunning;
        /// <summary>
        /// The status colour while the server or the client has started.
        /// </summary>
        private static readonly Color RunningColor = new(0.35f, 0.75f, 0.4f);
        /// <summary>
        /// The status colour while Steam support is compiled in and nothing has started.
        /// </summary>
        private static readonly Color IdleColor = new(0.55f, 0.55f, 0.55f);
        /// <summary>
        /// The status colour while Steam support is compiled out.
        /// </summary>
        private static readonly Color CompiledOutColor = new(0.9f, 0.65f, 0.2f);
        /// <summary>
        /// The fill of the version pill: a dark wash that reads on any tint.
        /// </summary>
        private static readonly Color StatusPillColor = new(0f, 0f, 0f, 0.25f);
        /// <summary>
        /// Steam's send rate, both minimum and maximum, when a send rate is unset, in bytes per second.
        /// </summary>
        private const long SteamDefaultSendRateBytes = 256L * 1024L;
        /// <summary>
        /// Steam's send buffer when the send buffer is unset, in bytes.
        /// </summary>
        private const long SteamDefaultSendBufferBytes = 512L * 1024L;
        /// <summary>
        /// Steam's connecting and idle timeout when a timeout is zero, in seconds.
        /// </summary>
        private const int SteamDefaultTimeoutSeconds = 10;
        /// <summary>
        /// The fewest clients the transport accepts as its maximum.
        /// </summary>
        private const int MinimumMaximumClients = 1;
        /// <summary>
        /// The bytes in one kibibyte.
        /// </summary>
        private const long KibibyteBytes = 1024L;
        /// <summary>
        /// The bytes in one mebibyte.
        /// </summary>
        private const long MebibyteBytes = 1024L * 1024L;
        /// <summary>
        /// The space above each group's header, which separates it from the group before.
        /// </summary>
        private const float GroupSpacing = 6f;
        /// <summary>
        /// The diameter of the status line's dot.
        /// </summary>
        private const float StatusDotSize = 8f;
        /// <summary>
        /// The width of a check's OK or Blocked column.
        /// </summary>
        private const float CheckResultWidth = 64f;
        /// <summary>
        /// The width of a row's button, such as Copy, Add or Remove.
        /// </summary>
        private const float RowButtonWidth = 64f;
        /// <summary>
        /// The gap between a row's text and its button.
        /// </summary>
        private const float RowButtonGap = 4f;
        /// <summary>
        /// The height of the Add Steamworks.NET button.
        /// </summary>
        private const float InstallButtonHeight = 26f;
        /// <summary>
        /// The height of the status box's top row.
        /// </summary>
        private const float StatusBoxHeight = 26f;
        /// <summary>
        /// The height of the version pill inside the status box.
        /// </summary>
        private const float StatusPillHeight = 16f;
        /// <summary>
        /// The corner radius of the status box.
        /// </summary>
        private const float StatusCornerRadius = 4f;
        /// <summary>
        /// The space inside the status box around its dot, text and pill.
        /// </summary>
        private const float StatusPadding = 8f;
        /// <summary>
        /// How strongly the state's colour tints the status box.
        /// </summary>
        private const float StatusFillAlpha = 0.12f;
        /// <summary>
        /// How strongly the state's colour draws the status box's border.
        /// </summary>
        private const float StatusBorderAlpha = 0.35f;

        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(disabled: true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            DrawStatusBox();
            DrawSteamworksInstall();
            DrawFakeAddressRow();

            DrawConnectionGroup();
            DrawSessionGroup();

            // Identity adds or removes a component and may end the pass, so the edits above are applied first.
            serializedObject.ApplyModifiedProperties();

            DrawIdentityGroup();

            serializedObject.Update();

            DrawAdvancedSection();
            DrawSimulatedConditionsGroup();

            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>
        /// Writes a byte count in the largest whole unit that reads cleanly.
        /// </summary>
        /// <param name="bytes">The count.</param>
        /// <returns>The count, such as "4 MiB" or "300 KiB".</returns>
        internal static string FormatBytes(long bytes)
        {
            if (bytes >= MebibyteBytes && bytes % MebibyteBytes == 0L)
                return $"{bytes / MebibyteBytes} MiB";

            return bytes >= KibibyteBytes ? $"{bytes / KibibyteBytes} KiB" : $"{bytes} B";
        }

        /// <summary>
        /// Writes a timeout in seconds, reading zero as Steam's default.
        /// </summary>
        /// <param name="seconds">The timeout, or zero for Steam's default.</param>
        /// <returns>The timeout, such as "15 s".</returns>
        internal static string FormatSeconds(int seconds) => $"{(seconds == 0 ? SteamDefaultTimeoutSeconds : seconds)} s";

        /// <summary>
        /// Reads the Steamworks.NET version, looks for Git and for a copy under <c>Assets</c> while the package is missing, subscribes to
        /// every inspected transport's state changes and to play mode changes, and builds the readout from the state as it stands.
        /// </summary>
        private void OnEnable()
        {
            if (SteamworksDetector.IsInstalled)
            {
                if (SteamworksDetector.TryGetInstalledVersion(out string version))
                    _versionText = $"Steamworks.NET {version}";
            }
            else
            {
                _isGitFound = SteamworksDetector.IsGitFound();
                SteamworksDetector.TryGetAssetsCopy(out _assetsCopyPath);
            }

            foreach (Object targetObject in targets)
            {
                if (targetObject is not FishworksTransport transport)
                    continue;

                transport.OnServerConnectionState += OnServerConnectionStateChanged;
                transport.OnClientConnectionState += OnClientConnectionStateChanged;
                transport.FakeAddressChanged += OnFakeAddressChanged;

                _subscribedTransports.Add(transport);
            }

            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;

            // A state reached before this inspector opened raises nothing to subscribe to, so the readout adopts what is already there.
            RefreshReadout();
        }

        /// <summary>
        /// Unsubscribes from everything <see cref="OnEnable"/> subscribed to, and stops watching a package request.
        /// </summary>
        /// <remarks>The request itself carries on, and a success recompiles the editor whether or not this inspector is open.</remarks>
        private void OnDisable()
        {
            EditorApplication.update -= OnAddRequestUpdated;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;

            foreach (FishworksTransport transport in _subscribedTransports)
            {
                transport.OnServerConnectionState -= OnServerConnectionStateChanged;
                transport.OnClientConnectionState -= OnClientConnectionStateChanged;
                transport.FakeAddressChanged -= OnFakeAddressChanged;
            }

            _subscribedTransports.Clear();

            // A request nothing watches any more could fail unseen, so the button is offered again rather than held back for the session.
            if (_addRequest is not null)
                SessionState.SetBool(SteamworksDetector.AddRequestedSessionKey, value: false);

            _addRequest = null;
        }

        /// <summary>
        /// Rebuilds the readout when an inspected transport's server changes state.
        /// </summary>
        /// <param name="serverConnectionStateArgs">The state change.</param>
        private void OnServerConnectionStateChanged(ServerConnectionStateArgs serverConnectionStateArgs) => RefreshAndRepaint();

        /// <summary>
        /// Rebuilds the readout when an inspected transport's client changes state.
        /// </summary>
        /// <param name="clientConnectionStateArgs">The state change.</param>
        private void OnClientConnectionStateChanged(ClientConnectionStateArgs clientConnectionStateArgs) => RefreshAndRepaint();

        /// <summary>
        /// Rebuilds the readout when Steam grants an inspected transport's server its fake address, or the address goes.
        /// </summary>
        /// <param name="fakeAddress">The fake address, or an empty string once it is gone.</param>
        private void OnFakeAddressChanged(string fakeAddress) => RefreshAndRepaint();

        /// <summary>
        /// Rebuilds the readout as play mode starts or ends.
        /// </summary>
        /// <param name="playModeStateChange">The change.</param>
        private void OnPlayModeStateChanged(PlayModeStateChange playModeStateChange) => RefreshAndRepaint();

        /// <summary>
        /// Shows what a package request came to once it has finished.
        /// </summary>
        /// <remarks>
        /// The Package Manager raises no event when a request finishes, so the request is checked each editor update while it is in
        /// flight, and the check is dropped as soon as it finishes.
        /// </remarks>
        private void OnAddRequestUpdated()
        {
            if (_addRequest is not { IsCompleted: true })
                return;

            EditorApplication.update -= OnAddRequestUpdated;

            _isInstallFailed = _addRequest.Status is StatusCode.Failure;

            // A failed request leaves the package missing, so the button is offered again.
            if (_isInstallFailed)
                SessionState.SetBool(SteamworksDetector.AddRequestedSessionKey, value: false);

            _installResultText = _isInstallFailed ? $"Steamworks.NET could not be added: {_addRequest.Error.message}" : "Steamworks.NET was added. Unity recompiles to turn Steam support on.";
            _addRequest = null;

            Repaint();
        }

        /// <summary>
        /// Rebuilds the readout and repaints the inspector.
        /// </summary>
        private void RefreshAndRepaint()
        {
            RefreshReadout();
            Repaint();
        }

        /// <summary>
        /// Builds the status line and the fake address row from whether Steam support is compiled in and, while playing, what the
        /// inspected transport runs.
        /// </summary>
        private void RefreshReadout()
        {
            _fakeAddress = string.Empty;
            _isFakeIpServerRunning = false;

            if (!SteamworksDetector.IsEnabled)
            {
                _statusText = SteamworksDetector.IsInstalled ? "Steam support is compiled out" : "Steamworks.NET is not installed";
                _statusColor = CompiledOutColor;

                return;
            }

            if (!Application.isPlaying)
            {
                _statusText = "Ready to start";
                _statusColor = IdleColor;

                return;
            }

            if (targets.Length != 1 || target is not FishworksTransport transport)
            {
                _statusText = "Select one transport to see its state";
                _statusColor = IdleColor;

                return;
            }

            LocalConnectionState serverState = transport.GetConnectionState(server: true);
            LocalConnectionState clientState = transport.GetConnectionState(server: false);

            _statusText = $"Server {serverState}, client {clientState}";
            _statusColor = serverState is LocalConnectionState.Started || clientState is LocalConnectionState.Started ? RunningColor : IdleColor;
            _isFakeIpServerRunning = transport.Addressing is FishworksAddressing.FakeIp && serverState is LocalConnectionState.Starting or LocalConnectionState.Started;
            _fakeAddress = transport.FakeAddress;
        }

        /// <summary>
        /// Draws the status box: a rounded box tinted by state, holding a dot, the state, and the Steamworks.NET version in a pill at
        /// the right. While Steam support is compiled out the box grows to hold the checklist under a divider, so the state and its
        /// causes read as one block.
        /// </summary>
        private void DrawStatusBox()
        {
            Color borderColor = new(_statusColor.r, _statusColor.g, _statusColor.b, StatusBorderAlpha);

            EditorGUILayout.Space(2f);

            // The group's rect is only known once layout has run, so the box is painted on Repaint, behind the rows drawn into it.
            Rect boxRect = EditorGUILayout.BeginVertical();

            if (Event.current.type is EventType.Repaint)
            {
                Color fillColor = new(_statusColor.r, _statusColor.g, _statusColor.b, StatusFillAlpha);

                GUI.DrawTexture(boxRect, Texture2D.whiteTexture, ScaleMode.StretchToFill, alphaBlend: true, imageAspect: 0f, fillColor, borderWidth: 0f, StatusCornerRadius);
                GUI.DrawTexture(boxRect, Texture2D.whiteTexture, ScaleMode.StretchToFill, alphaBlend: true, imageAspect: 0f, borderColor, borderWidth: 1f, StatusCornerRadius);
            }

            DrawStatusHeader(EditorGUILayout.GetControlRect(hasLabel: false, StatusBoxHeight));

            if (!SteamworksDetector.IsEnabled)
            {
                Rect dividerRect = EditorGUILayout.GetControlRect(hasLabel: false, height: 1f);

                EditorGUI.DrawRect(new Rect(dividerRect.x + StatusPadding, dividerRect.y, dividerRect.width - StatusPadding * 2f, 1f), borderColor);
                DrawChecks();
                EditorGUILayout.Space(StatusPadding / 2f);
            }

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(2f);
        }

        /// <summary>
        /// Draws the status box's top row: the dot, the state, and the version pill.
        /// </summary>
        /// <param name="boxRect">The row, spanning the box's width.</param>
        private void DrawStatusHeader(Rect boxRect)
        {
            Rect dotRect = new(boxRect.x + StatusPadding, boxRect.y + (boxRect.height - StatusDotSize) / 2f, StatusDotSize, StatusDotSize);

            GUI.DrawTexture(dotRect, Texture2D.whiteTexture, ScaleMode.StretchToFill, alphaBlend: true, imageAspect: 0f, _statusColor, borderWidth: 0f, StatusDotSize / 2f);

            float pillWidth = 0f;

            if (_versionText.Length > 0)
            {
                GUIContent versionGuiContent = new(_versionText);
                Vector2 versionSize = EditorStyles.miniLabel.CalcSize(versionGuiContent);
                pillWidth = versionSize.x + StatusPadding * 2f;
                Rect pillRect = new(boxRect.xMax - pillWidth - StatusPadding / 2f, boxRect.y + (boxRect.height - StatusPillHeight) / 2f, pillWidth, StatusPillHeight);

                GUI.DrawTexture(pillRect, Texture2D.whiteTexture, ScaleMode.StretchToFill, alphaBlend: true, imageAspect: 0f, StatusPillColor, borderWidth: 0f, StatusPillHeight / 2f);
                GUI.Label(new Rect(pillRect.x + StatusPadding, pillRect.y, versionSize.x, pillRect.height), versionGuiContent, EditorStyles.miniLabel);
            }

            Rect textRect = new(dotRect.xMax + StatusPadding, boxRect.y, boxRect.width - (dotRect.xMax - boxRect.x) - StatusPadding * 2f - pillWidth, boxRect.height);

            EditorGUI.LabelField(textRect, _statusText);
        }

        /// <summary>
        /// Draws why Steam support is compiled out, inside the status box, as one line per check saying what blocks it and how to fix
        /// that.
        /// </summary>
        private void DrawChecks()
        {
            if (SteamworksDetector.IsInstalled)
            {
                DrawCheck(isPassed: true, _versionText.Length > 0 ? $"{_versionText} installed" : "Steamworks.NET installed");
            }
            else if (_assetsCopyPath.Length > 0)
            {
                DrawCheck(isPassed: false, $"Steamworks.NET is under Assets, where Fishworks.NET cannot see it: delete that copy ({_assetsCopyPath}), then add the package here");
            }
            else
            {
                DrawCheck(isPassed: false, "Steamworks.NET is not installed: add it below");
                DrawCheck(_isGitFound, _isGitFound ? "Git on the editor's path, for adding the package" : "Git is not on the editor's path: install it and restart Unity, or copy the com.rlabrecque.steamworks.net folder from Steamworks.NET's repository into Packages");
            }

            if (SteamworksDetector.IsDisabledByDefine)
                DrawCheck(isPassed: false, "DISABLESTEAMWORKS is defined: remove it from Scripting Define Symbols");
            else
                DrawCheck(isPassed: true, "DISABLESTEAMWORKS not defined");

            if (SteamworksDetector.IsBuildTargetSupported)
                DrawCheck(isPassed: true, $"Build target supported ({EditorUserBuildSettings.activeBuildTarget})");
            else
                DrawCheck(isPassed: false, $"Build target {EditorUserBuildSettings.activeBuildTarget} is not supported: switch to Windows, macOS or Linux");
        }

        /// <summary>
        /// Draws, under the status box while Steamworks.NET is missing, the button that adds it or the Git download link, what the last
        /// request came to, and the project link.
        /// </summary>
        private void DrawSteamworksInstall()
        {
            if (_installResultText.Length > 0)
                EditorGUILayout.HelpBox(_installResultText, _isInstallFailed ? MessageType.Error : MessageType.Info);

            // Adding the package beside a copy under Assets would leave two assemblies of one name, so the copy has to go first.
            if (SteamworksDetector.IsInstalled || _assetsCopyPath.Length > 0)
                return;

            // The key outlives this inspector, so a request made before it was reselected still hides the button until the recompile.
            if (_addRequest is not null || SessionState.GetBool(SteamworksDetector.AddRequestedSessionKey, defaultValue: false))
            {
                EditorGUILayout.LabelField("Adding Steamworks.NET... Unity recompiles when it is done.");
            }
            else if (_isGitFound)
            {
                if (GUILayout.Button("Add Steamworks.NET", GUILayout.Height(InstallButtonHeight)))
                    AddSteamworks();
            }
            else
            {
                FishworksEditorGUI.DrawLinkButton("Download Git", SteamworksDetector.GitDownloadUrl);
            }

            FishworksEditorGUI.DrawLinkButton("Steamworks.NET on GitHub", SteamworksDetector.RepositoryUrl);
        }

        /// <summary>
        /// Asks the Package Manager to add Steamworks.NET, and watches the request until it finishes.
        /// </summary>
        private void AddSteamworks()
        {
            _installResultText = string.Empty;
            _isInstallFailed = false;

            SessionState.SetBool(SteamworksDetector.AddRequestedSessionKey, value: true);

            _addRequest = Client.Add(SteamworksDetector.PackageUrl);

            EditorApplication.update += OnAddRequestUpdated;
        }

        /// <summary>
        /// Draws, while a Fake IP server runs, the fake address clients connect to, with a button that copies it.
        /// </summary>
        private void DrawFakeAddressRow()
        {
            if (!_isFakeIpServerRunning)
                return;

            Rect rowRect = EditorGUILayout.GetControlRect();
            bool isGranted = _fakeAddress.Length > 0;
            float buttonWidth = isGranted ? RowButtonWidth + RowButtonGap : 0f;

            EditorGUI.LabelField(new Rect(rowRect.x, rowRect.y, rowRect.width - buttonWidth, rowRect.height), "Server's Fake Address", isGranted ? _fakeAddress : "Waiting for Steam to grant one");

            if (isGranted && GUI.Button(new Rect(rowRect.xMax - RowButtonWidth, rowRect.y, RowButtonWidth, rowRect.height), "Copy", EditorStyles.miniButton))
                EditorGUIUtility.systemCopyBuffer = _fakeAddress;
        }

        /// <summary>
        /// Draws the Connection group: the addressing, the fields it decides one level in, and the server's interface.
        /// </summary>
        /// <remarks>
        /// The addressing, the port, the bind address and the interface are read when a side starts, so they are greyed out while
        /// playing. The server a client connects to and the relay setting are read at each later start or link, so they stay editable.
        /// </remarks>
        private void DrawConnectionGroup()
        {
            SerializedProperty addressingSerializedProperty = serializedObject.FindProperty("_addressing");

            DrawHeader("Connection");

            using (new EditorGUI.DisabledScope(Application.isPlaying))
                EditorGUILayout.PropertyField(addressingSerializedProperty);

            // Drawn only while the selection agrees, so no field is ever labelled by another object's addressing.
            if (!addressingSerializedProperty.hasMultipleDifferentValues)
            {
                FishworksAddressing addressing = (FishworksAddressing)addressingSerializedProperty.intValue;

                // Every field here means what the addressing says it means, so all are drawn one level in under it.
                using (new EditorGUI.IndentLevelScope())
                {
                    if (addressing is FishworksAddressing.SteamId)
                        FishworksEditorGUI.DrawUnsignedFieldWithUnit(serializedObject.FindProperty("_remoteSteamId"), "Remote Steam ID", string.Empty, long.MaxValue);
                    else
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("_remoteAddress"));

                    using (new EditorGUI.DisabledScope(Application.isPlaying))
                    {
                        // A fake address carries the port Steam granted, so only the other two addressings have a port to agree on.
                        if (addressing is not FishworksAddressing.FakeIp)
                            DrawLabelledProperty(serializedObject.FindProperty("_port"), addressing is FishworksAddressing.SteamId ? "Virtual Port" : "Port");

                        // Only an IP address server binds a local address; the other addressings listen by identity.
                        if (addressing is FishworksAddressing.IpAddress)
                            EditorGUILayout.PropertyField(serializedObject.FindProperty("_bindAddress"));
                    }

                    // Only Steam ID links can go direct; a fake IP always rides the relay, and an address is dialled as given.
                    if (addressing is FishworksAddressing.SteamId)
                        DrawLabelledProperty(serializedObject.FindProperty("_relayOnlyEnabled"), "Relay Only");
                }
            }

            using (new EditorGUI.DisabledScope(Application.isPlaying))
                DrawLabelledProperty(serializedObject.FindProperty("_gameServerEnabled"), "Game Server");
        }

        /// <summary>
        /// Draws the Session group: how many clients may join, and whether they learn each other's SteamIDs.
        /// </summary>
        /// <remarks>
        /// The maximum is read as each client arrives, so it stays editable while playing. Sharing is started when the transport
        /// initializes, which a value written here does not reach, so it is greyed out while playing.
        /// </remarks>
        private void DrawSessionGroup()
        {
            SerializedProperty maximumClientsSerializedProperty = serializedObject.FindProperty("_maximumClients");

            DrawHeader("Session");
            EditorGUILayout.PropertyField(maximumClientsSerializedProperty);

            // Corrected only while the selection agrees, so one object's value is never written over the others.
            if (!maximumClientsSerializedProperty.hasMultipleDifferentValues && maximumClientsSerializedProperty.intValue < MinimumMaximumClients)
                maximumClientsSerializedProperty.intValue = MinimumMaximumClients;

            using (new EditorGUI.DisabledScope(Application.isPlaying))
                DrawLabelledProperty(serializedObject.FindProperty("_shareSteamIdsEnabled"), "Share Steam IDs");
        }

        /// <summary>
        /// Draws the Identity group: the optional ticket authenticator on this GameObject, with a button that adds it, or removes it
        /// once added.
        /// </summary>
        /// <remarks>
        /// Drawn for a single transport only. FishNet reads its authenticator when it initializes, so the button is greyed out while
        /// playing.
        /// </remarks>
        private void DrawIdentityGroup()
        {
            if (targets.Length != 1 || target is not FishworksTransport transport)
                return;

            GameObject gameObject = transport.gameObject;
            SteamTicketAuthenticator steamTicketAuthenticator = gameObject.GetComponent<SteamTicketAuthenticator>();
            bool isPresent = steamTicketAuthenticator != null;

            DrawHeader("Identity");

            Rect rowRect = EditorGUILayout.GetControlRect();
            GUIContent labelGuiContent = new("Ticket Authentication", "Admits a client only once Steam confirms its auth ticket. Assign it as the ServerManager's Authenticator if FishNet does not find it here.");

            EditorGUI.LabelField(new Rect(rowRect.x, rowRect.y, rowRect.width - RowButtonWidth - RowButtonGap, rowRect.height), labelGuiContent, new GUIContent(isPresent ? "On" : "Off"));

            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                if (!GUI.Button(new Rect(rowRect.xMax - RowButtonWidth, rowRect.y, RowButtonWidth, rowRect.height), isPresent ? "Remove" : "Add", EditorStyles.miniButton))
                    return;
            }

            if (isPresent)
                Undo.DestroyObjectImmediate(steamTicketAuthenticator);
            else
                Undo.AddComponent<SteamTicketAuthenticator>(gameObject);

            // The click ends this inspector's pass, which no longer matches the components it was laid out for.
            GUIUtility.ExitGUI();
        }

        /// <summary>
        /// Draws the collapsed Advanced section with Steam's timeouts, send rates and buffer, summarised while it is collapsed.
        /// </summary>
        /// <remarks>Each value is handed to the links opened after it is set, so none is greyed out while playing.</remarks>
        private void DrawAdvancedSection()
        {
            SerializedProperty connectingTimeoutSecondsSerializedProperty = serializedObject.FindProperty("_connectingTimeoutSeconds");
            SerializedProperty idleTimeoutSecondsSerializedProperty = serializedObject.FindProperty("_idleTimeoutSeconds");
            SerializedProperty sendRateMinimumSerializedProperty = serializedObject.FindProperty("_sendRateMinimumBytesPerSecond");
            SerializedProperty sendRateMaximumSerializedProperty = serializedObject.FindProperty("_sendRateMaximumBytesPerSecond");
            SerializedProperty sendBufferSizeSerializedProperty = serializedObject.FindProperty("_sendBufferSizeBytes");
            long sendRateMinimumBytes = GetEffectiveBytes(sendRateMinimumSerializedProperty.longValue, SteamDefaultSendRateBytes);
            long sendRateMaximumBytes = GetEffectiveBytes(sendRateMaximumSerializedProperty.longValue, SteamDefaultSendRateBytes);
            long sendBufferSizeBytes = GetEffectiveBytes(sendBufferSizeSerializedProperty.longValue, SteamDefaultSendBufferBytes);
            string summary = $"{FormatSeconds(connectingTimeoutSecondsSerializedProperty.intValue)} / {FormatSeconds(idleTimeoutSecondsSerializedProperty.intValue)} timeouts, {FormatBytes(sendRateMinimumBytes)} to {FormatBytes(sendRateMaximumBytes)}/s, {FormatBytes(sendBufferSizeBytes)} buffer";

            EditorGUILayout.Space(GroupSpacing);

            if (FishworksEditorGUI.DrawSection("Advanced", summary, isExpandedByDefault: false))
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    FishworksEditorGUI.DrawPropertyFieldWithUnit(connectingTimeoutSecondsSerializedProperty, "Connecting Timeout", "s");
                    FishworksEditorGUI.DrawPropertyFieldWithUnit(idleTimeoutSecondsSerializedProperty, "Idle Timeout", "s");
                    FishworksEditorGUI.DrawKibibyteField(sendRateMinimumSerializedProperty, "Minimum Send Rate", "KiB/s");
                    FishworksEditorGUI.DrawKibibyteField(sendRateMaximumSerializedProperty, "Maximum Send Rate", "KiB/s");
                    FishworksEditorGUI.DrawKibibyteField(sendBufferSizeSerializedProperty, "Send Buffer Size", "KiB");
                }
            }

            // Drawn while the section is collapsed too, since a warning nobody sees is no use. Judged only while the selection agrees, so
            // a warning never describes one object by another's settings.
            if (!sendRateMinimumSerializedProperty.hasMultipleDifferentValues && !sendRateMaximumSerializedProperty.hasMultipleDifferentValues && sendRateMinimumBytes > sendRateMaximumBytes)
                EditorGUILayout.HelpBox("The minimum send rate is above the maximum. Lower it, or raise the maximum to match. Zero reads as Steam's default, 256 KiB/s.", MessageType.Warning);

            if (!sendBufferSizeSerializedProperty.hasMultipleDifferentValues && sendBufferSizeBytes < FishworksTransport.ReliableMaximumTransmissionUnit)
                EditorGUILayout.HelpBox($"The send buffer is smaller than one reliable message, so a full-size message could never be sent. Keep it at {FormatBytes(FishworksTransport.ReliableMaximumTransmissionUnit)} or more, or zero for Steam's default.", MessageType.Warning);
        }

        /// <summary>
        /// Draws the Simulated Conditions group: the toggle, and one level in while it is on, the delay, the jitter and the chances.
        /// </summary>
        /// <remarks>The transport hands an edited value to Steam at once while playing, so nothing here is greyed out.</remarks>
        private void DrawSimulatedConditionsGroup()
        {
            SerializedProperty simulatedConditionsEnabledSerializedProperty = serializedObject.FindProperty("_simulatedConditionsEnabled");

            DrawHeader("Simulated Conditions");
            DrawLabelledProperty(simulatedConditionsEnabledSerializedProperty, "Enabled");

            if (simulatedConditionsEnabledSerializedProperty.hasMultipleDifferentValues || !simulatedConditionsEnabledSerializedProperty.boolValue)
                return;

            using (new EditorGUI.IndentLevelScope())
            {
                FishworksEditorGUI.DrawUnsignedFieldWithUnit(serializedObject.FindProperty("_simulatedLatencyMilliseconds"), "Latency", "ms", uint.MaxValue);
                FishworksEditorGUI.DrawUnsignedFieldWithUnit(serializedObject.FindProperty("_simulatedJitterMilliseconds"), "Jitter", "ms", uint.MaxValue);
                DrawChanceSlider(serializedObject.FindProperty("_simulatedPacketLossChance"), "Packet Loss");
                DrawChanceSlider(serializedObject.FindProperty("_simulatedOutOfOrderChance"), "Out Of Order");
                DrawChanceSlider(serializedObject.FindProperty("_simulatedDuplicateChance"), "Duplicate");
            }

            EditorGUILayout.HelpBox("The conditions apply to every Steam link in the process, and to outgoing packets only. The host's own client is not affected. They stack with FishNet's LatencySimulator when both are on.", MessageType.Info);
        }

        /// <summary>
        /// Draws a group's header in bold, as Unity heads its own inspector groups.
        /// </summary>
        /// <param name="title">The group's name.</param>
        private static void DrawHeader(string title)
        {
            EditorGUILayout.Space(GroupSpacing);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        /// <summary>
        /// Draws a property under a label of its own, keeping the tooltip its field carries.
        /// </summary>
        /// <param name="serializedProperty">The property to draw.</param>
        /// <param name="label">The label, used where the field's name reads wrongly, such as one ending in Enabled.</param>
        private static void DrawLabelledProperty(SerializedProperty serializedProperty, string label) => EditorGUILayout.PropertyField(serializedProperty, new GUIContent(label, serializedProperty.tooltip));

        /// <summary>
        /// Draws a chance as a slider from 0 to 1.
        /// </summary>
        /// <param name="chanceSerializedProperty">The <see cref="float"/> property holding the chance.</param>
        /// <param name="label">The label, used in place of the property's name.</param>
        private static void DrawChanceSlider(SerializedProperty chanceSerializedProperty, string label) => EditorGUILayout.Slider(chanceSerializedProperty, leftValue: 0f, rightValue: 1f, new GUIContent(label, chanceSerializedProperty.tooltip));

        /// <summary>
        /// Draws one check as OK or Blocked beside what it found.
        /// </summary>
        /// <param name="isPassed">Whether the check passed.</param>
        /// <param name="description">What it found, and how to fix it when it failed.</param>
        private static void DrawCheck(bool isPassed, string description)
        {
            Rect rowRect = EditorGUILayout.GetControlRect();

            // Inset to line up with the status text above, inside the box's border.
            rowRect.xMin += StatusPadding;
            rowRect.xMax -= StatusPadding;

            Rect resultRect = new(rowRect.x, rowRect.y, CheckResultWidth, rowRect.height);
            Color previousColor = GUI.contentColor;

            GUI.contentColor = isPassed ? RunningColor : CompiledOutColor;
            EditorGUI.LabelField(resultRect, isPassed ? "OK" : "Blocked", EditorStyles.boldLabel);
            GUI.contentColor = previousColor;

            EditorGUI.LabelField(new Rect(resultRect.xMax, rowRect.y, rowRect.width - resultRect.width, rowRect.height), description);
        }

        /// <summary>
        /// Gets the byte count Steam uses for a send setting.
        /// </summary>
        /// <param name="bytes">The setting, or <see cref="FishworksTransport.UnsetSendSetting"/> for Steam's default.</param>
        /// <param name="steamDefaultBytes">The count Steam uses when the setting is unset.</param>
        /// <returns>The setting, or <paramref name="steamDefaultBytes"/> when it is unset.</returns>
        private static long GetEffectiveBytes(long bytes, long steamDefaultBytes) => bytes is FishworksTransport.UnsetSendSetting ? steamDefaultBytes : bytes;
    }
}
