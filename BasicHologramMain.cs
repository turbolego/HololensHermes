//
// Comment out this preprocessor definition to disable all of the
// sample content.
//
// To remove the content after disabling it:
//     * Remove the unused code from this file.
//     * Delete the Content folder provided with this template.
//
#define DRAW_SAMPLE_CONTENT

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using Windows.Gaming.Input;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Holographic;
using Windows.Perception.Spatial;
using Windows.UI.Core;
using Windows.UI.Input.Spatial;

using HololensHermes.Common;
using HololensHermes.Services;
using System.Threading.Tasks;
using Windows.Foundation;
using System.Collections.Generic;
using System.Numerics;
using HololensHermes.Models;
using HololensHermes.Navigation;

#if DRAW_SAMPLE_CONTENT
using HololensHermes.Content;
#endif

namespace HololensHermes
{
    /// <summary>
    /// Updates, renders, and presents holographic content using Direct3D.
    /// </summary>
    internal class HolographicTemplateAppMain : IDisposable
    {

#if DRAW_SAMPLE_CONTENT
        // Renders a 2D floor plan overlay and spatial target markers.
        // FloorPlanRenderer renders the world-locked floor-plan quad;
        // AnchorRenderer shows pulsing target markers at POI anchors.
        // SpatialMappingRenderer optionally visualizes the scanned room mesh.
        private FloorPlanRenderer floorPlanRenderer;
        private AnchorRenderer anchorRenderer;
        private SpatialMappingRenderer spatialMappingRenderer;
        private ConversationPanelRenderer conversationPanelRenderer;
        private HologramModelRenderer hologramModelRenderer;
        private readonly RoomMapStore roomMapStore = new RoomMapStore();
        private readonly ConcurrentQueue<HologramPackage> pendingHologramPackages =
            new ConcurrentQueue<HologramPackage>();
        private readonly ConcurrentQueue<bool> pendingHologramRemovals = new ConcurrentQueue<bool>();
        private readonly ConcurrentQueue<Action> pendingConversationUiActions = new ConcurrentQueue<Action>();
        private readonly ConcurrentQueue<Action> pendingTextEntryPanelUpdates = new ConcurrentQueue<Action>();
#if TDLIB
        private TelegramConversationController conversationController;
        private HoloTextEntryPanel textEntryPanel;
#else
        private ConversationController conversationController;
#endif
        private GuidanceFeedbackService conversationSpeechService;

        private SpatialInputHandler spatialInputHandler;
        private CompassService compassService;
        private GuidanceFeedbackService guidanceFeedbackService;
        private NavigationRoute activeRoute;
        private int activeWaypointIndex;
        private AccessibleGuidanceInstruction activeGuidanceInstruction;

        // Floor plan state passed from CalibrationService + FloorPlanService each frame.
        private Vector3 floorPlanWorldCenter = Vector3.Zero;
        private AffineFloorPlanTransform floorPlanTransform = new AffineFloorPlanTransform();
        private bool floorPlanTransformValid = false;
        private FloorPlan activeFloorPlan;
#endif

        // Cached reference to device resources.
        private DeviceResources deviceResources;

        // Render loop timer.
        private readonly StepTimer timer = new StepTimer();

        // Keep track of mouse input.
        bool pointerPressed = false;

        // Represents the holographic space around the user.
        HolographicSpace holographicSpace;

        // SpatialLocator that is attached to the default HolographicDisplay.
        SpatialLocator spatialLocator;

        // A stationary reference frame based on spatialLocator.
        private SpatialStationaryFrameOfReference stationaryReferenceFrame;
        private string currentFrameId;
        private RoomMapCaptureService roomMapCapture;

        // Keep track of gamepads.
        private class GamepadWithButtonState
        {
            public Windows.Gaming.Input.Gamepad gamepad;
            public bool buttonAWasPressedLastFrame;
            public GamepadWithButtonState(
                Windows.Gaming.Input.Gamepad gamepad,
                bool buttonAWasPressedLastFrame)
            {
                this.gamepad = gamepad;
                this.buttonAWasPressedLastFrame = buttonAWasPressedLastFrame;
            }
        };
        List<GamepadWithButtonState> gamepads = new List<GamepadWithButtonState>();

        // Cache whether or not the HolographicCamera.Display property can be accessed.
        bool canGetHolographicDisplayForCamera = false;

        // Cache whether or not the HolographicDisplay.GetDefault() method can be called.
        bool canGetDefaultHolographicDisplay = false;

        // Cache whether or not the HolographicCameraRenderingParameters.CommitDirect3D11DepthBuffer() method can be called.
        bool canCommitDirect3D11DepthBuffer = false;

        /// <summary>
        /// Loads and initializes application assets when the application is loaded.
        /// </summary>
        /// <param name="deviceResources"></param>
        public HolographicTemplateAppMain(DeviceResources deviceResources)
        {
            this.deviceResources = deviceResources;

            // Register to be notified if the Direct3D device is lost.
            this.deviceResources.DeviceLost += this.OnDeviceLost;
            this.deviceResources.DeviceRestored += this.OnDeviceRestored;

            // If connected, a game controller can also be used for input.
            Gamepad.GamepadAdded += this.OnGamepadAdded;
            Gamepad.GamepadRemoved += this.OnGamepadRemoved;

            foreach (var gamepad in Gamepad.Gamepads)
            {
                OnGamepadAdded(null, gamepad);
            }

            canGetHolographicDisplayForCamera = Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent("Windows.Graphics.Holographic.HolographicCamera", "Display");
            canGetDefaultHolographicDisplay = Windows.Foundation.Metadata.ApiInformation.IsMethodPresent("Windows.Graphics.Holographic.HolographicDisplay", "GetDefault");
            canCommitDirect3D11DepthBuffer = Windows.Foundation.Metadata.ApiInformation.IsMethodPresent("Windows.Graphics.Holographic.HolographicCameraRenderingParameters", "CommitDirect3D11DepthBuffer");
        }

        public void SetHolographicSpace(HolographicSpace holographicSpace)
        {
            this.holographicSpace = holographicSpace;

            // 
            // TODO: Add code here to initialize your content.
            // 

#if DRAW_SAMPLE_CONTENT
            // Initialize the sample hologram.
            floorPlanRenderer = new FloorPlanRenderer(deviceResources);
            anchorRenderer = new AnchorRenderer(deviceResources);
            spatialMappingRenderer = new SpatialMappingRenderer(deviceResources);
            conversationPanelRenderer = new ConversationPanelRenderer(deviceResources);
            hologramModelRenderer = new HologramModelRenderer(deviceResources, roomMapStore);
            conversationSpeechService = new GuidanceFeedbackService();
#if TDLIB
            textEntryPanel = new HoloTextEntryPanel();
            textEntryPanel.Completed += (request, text, cancelled) =>
                conversationController.CompleteTextEntry(request, text, cancelled);
            textEntryPanel.UiOperationFailed += ReportTextEntryPanelFailure;
            textEntryPanel.AttachToWindow(CoreWindow.GetForCurrentThread());
            conversationController = new TelegramConversationController(ShowConversationText, ShowTelegramConversation,
                (bytes, caption, cancellationToken) => conversationPanelRenderer.SetImageAsync(bytes, cancellationToken, caption),
                package => pendingHologramPackages.Enqueue(package),
                () => pendingHologramRemovals.Enqueue(true),
                conversationSpeechService.SpeakAsync, conversationSpeechService.StopSpeech, new MediaCaptureService(),
                roomMapCapture = new RoomMapCaptureService(),
                roomMapStore,
                request =>
                {
                    AppLogger.Info("InputPanel", "Native form mode=" + (request == null ? "none" : request.Mode));
                    pendingTextEntryPanelUpdates.Enqueue(() => textEntryPanel.Show(request));
                },
                () => !conversationSpeechService.IsSpeaking,
                () => hologramModelRenderer?.ToggleCoverage() == true);
#else
            conversationController = new ConversationController(ShowConversationText, new MediaCaptureService(),
                (address, token) => new TelegramService(address, token), conversationSpeechService.SpeakAsync,
                (bytes, cancellationToken) => conversationPanelRenderer.SetImageAsync(bytes, cancellationToken),
                conversationSpeechService.StopSpeech);
#endif
            InitializeConversationPanel();
            InitializeHologramModelRenderer();

            spatialInputHandler = new SpatialInputHandler();

            // Initialize compass for heading-based dome rotation
            compassService = new CompassService();
            compassService.Initialize();

            guidanceFeedbackService = new GuidanceFeedbackService();
#endif

            ConfigureRoomMapCapture();

            if (canGetDefaultHolographicDisplay)
            {
                // Subscribe for notifications about changes to the state of the default HolographicDisplay 
                // and its SpatialLocator.
                HolographicSpace.IsAvailableChanged += this.OnHolographicDisplayIsAvailableChanged;
            }

            // Acquire the current state of the default HolographicDisplay and its SpatialLocator.
            OnHolographicDisplayIsAvailableChanged(null, null);

            // Respond to camera added events by creating any resources that are specific
            // to that camera, such as the back buffer render target view.
            // When we add an event handler for CameraAdded, the API layer will avoid putting
            // the new camera in new HolographicFrames until we complete the deferral we created
            // for that handler, or return from the handler without creating a deferral. This
            // allows the app to take more than one frame to finish creating resources and
            // loading assets for the new holographic camera.
            // This function should be registered before the app creates any HolographicFrames.
            holographicSpace.CameraAdded += this.OnCameraAdded;

            // Respond to camera removed events by releasing resources that were created for that
            // camera.
            // When the app receives a CameraRemoved event, it releases all references to the back
            // buffer right away. This includes render target views, Direct2D target bitmaps, and so on.
            // The app must also ensure that the back buffer is not attached as a render target, as
            // shown in DeviceResources.ReleaseResourcesForBackBuffer.
            holographicSpace.CameraRemoved += this.OnCameraRemoved;

            // Notes on spatial tracking APIs:
            // * Stationary reference frames are designed to provide a best-fit position relative to the
            //   overall space. Individual positions within that reference frame are allowed to drift slightly
            //   as the device learns more about the environment.
            // * When precise placement of individual holograms is required, a SpatialAnchor should be used to
            //   anchor the individual hologram to a position in the real world - for example, a point the user
            //   indicates to be of special interest. Anchor positions do not drift, but can be corrected; the
            //   anchor will use the corrected position starting in the next frame after the correction has
            //   occurred.
        }

        public void Dispose()
        {
#if DRAW_SAMPLE_CONTENT
            if (conversationController != null)
            {
                conversationController.Dispose();
                conversationController = null;
            }
            if (conversationSpeechService != null)
            {
                conversationSpeechService.Dispose();
                conversationSpeechService = null;
            }
            if (floorPlanRenderer != null)
            {
                floorPlanRenderer.Dispose();
                floorPlanRenderer = null;
            }
            if (anchorRenderer != null)
            {
                anchorRenderer.Dispose();
                anchorRenderer = null;
            }
            if (spatialMappingRenderer != null)
            {
                spatialMappingRenderer.Dispose();
                spatialMappingRenderer = null;
            }
            if (hologramModelRenderer != null)
            {
                hologramModelRenderer.Dispose();
                hologramModelRenderer = null;
            }
            if (conversationPanelRenderer != null)
            {
                conversationPanelRenderer.Dispose();
                conversationPanelRenderer = null;
            }
#endif
            if (compassService != null)
            {
                compassService.Dispose();
                compassService = null;
            }
            if (guidanceFeedbackService != null)
            {
                guidanceFeedbackService.Dispose();
                guidanceFeedbackService = null;
            }
        }

        /// <summary>
        /// Updates the application state once per frame.
        /// </summary>
        public HolographicFrame Update()
        {
            // Before doing the timer update, there is some work to do per-frame
            // to maintain holographic rendering. First, we will get information
            // about the current frame.

            // The HolographicFrame has information that the app needs in order
            // to update and render the current frame. The app begins each new
            // frame by calling CreateNextFrame.
            HolographicFrame holographicFrame = holographicSpace.CreateNextFrame();

            // Get a prediction of where holographic cameras will be when this frame
            // is presented.
            HolographicFramePrediction prediction = holographicFrame.CurrentPrediction;

            // Back buffers can change from frame to frame. Validate each buffer, and recreate
            // resource views and depth buffers as needed.
            deviceResources.EnsureCameraResources(holographicFrame, prediction);

#if DRAW_SAMPLE_CONTENT
                if (stationaryReferenceFrame != null)
                {
                    // Check for new input state since the last frame.
                    for (int i = 0; i < gamepads.Count; ++i)
                    {
                        bool buttonDownThisUpdate = (gamepads[i].gamepad.GetCurrentReading().Buttons & GamepadButtons.A) == GamepadButtons.A;
                        if (buttonDownThisUpdate && !gamepads[i].buttonAWasPressedLastFrame)
                        {
                            pointerPressed = true;
                        }
                        gamepads[i].buttonAWasPressedLastFrame = buttonDownThisUpdate;
                    }

                    // Always obtain the current head pose every frame so the content
                    // tracks the user as they move through the room.
                    SpatialPointerPose headPose = SpatialPointerPose.TryGetAtTimestamp(
                        stationaryReferenceFrame.CoordinateSystem, prediction.Timestamp);
                    if (headPose == null)
                    {
                        // Tracking is unavailable for this frame: stop any drag/rotation
                        // but keep queued holograms and the frame timer running.
                        hologramModelRenderer?.EndInteraction();
                    }
                    if (headPose != null)
                    {
                    var head = new HeadPose(headPose.Head.Position, headPose.Head.ForwardDirection);
                    PlacePendingHolograms(head);
                    conversationPanelRenderer.PlaceOnce(headPose);
                    conversationPanelRenderer.SetGestureActions(conversationController.AvailableGestureActions);
                    conversationPanelRenderer.ContinuousVoiceMode = conversationController.ContinuousVoiceMode;
                    conversationPanelRenderer.SetGaze(headPose);
                    SpatialInteractionSourceState pointerState = spatialInputHandler.CheckForInput();
                    SpatialInteractionSourceState pointerUpdate = spatialInputHandler.CheckForUpdate();
                    bool released = spatialInputHandler.CheckForRelease();
                    if (released)
                        hologramModelRenderer?.EndInteraction();

                    HeadPose? interactionPose = null;
                    bool isHeld = !released && (pointerState != null || pointerUpdate != null);
                    if (pointerState != null || pointerUpdate != null)
                    {
                        var source = pointerState ?? pointerUpdate;
                        // The grip pose is the tracked hand/controller position;
                        // SpatialPointerPose.Head is the head, so use the source
                        // location for dragging and its pointer pose for forward.
                        var location = source.Properties?.TryGetLocation(
                            stationaryReferenceFrame.CoordinateSystem);
                        if (location != null && location.Position.HasValue)
                        {
                            var pointerPose = location.SourcePointerPose;
                            var forward = pointerPose != null
                                ? pointerPose.ForwardDirection
                                : head.Forward;
                            interactionPose = new HeadPose(location.Position.Value, forward);
                        }
                    }

                    if (pointerState != null || pointerPressed)
                    {
                        var inputPose = pointerState == null ? headPose :
                            pointerState.TryGetPointerPose(stationaryReferenceFrame.CoordinateSystem);
                        var action = conversationPanelRenderer.HitTest(inputPose);
#if TDLIB
                        if (action == ConversationGestureAction.None)
                            conversationController.RequestTextEntry();
                        else
#endif
                        if (action == ConversationGestureAction.None ||
                            (action == ConversationGestureAction.NextPage && conversationPanelRenderer.CanAdvancePage))
                            conversationPanelRenderer.NextPage();
                        else if (action != ConversationGestureAction.NextPage)
                            conversationController.ActivateGesture(action);
                    }
                    pointerPressed = false;

                    // Drive model selection, hand move, and gaze rotation while a
                    // spatial source is held. The manipulator is pure C#; this call
                    // only supplies current poses and press state.
                    hologramModelRenderer?.Update(timer, head, interactionPose, isHeld);

                    // Read the latest compass heading (updated on background thread by CompassService)
                    float compassHeading = compassService?.CurrentHeadingDegrees ?? 0f;

                    // Pass per-frame state to the renderers.
                    UpdateFloorPlanState(headPose, compassHeading);
                    UpdateAccessibleGuidance(headPose);
                    floorPlanRenderer.UpdateWorldTransform(floorPlanWorldCenter, floorPlanTransform, compassHeading);
                    anchorRenderer.UpdateWorldTransform(floorPlanWorldCenter, floorPlanTransform, compassHeading);
                    spatialMappingRenderer.Update(headPose);
                    }
                }
#endif

            timer.Tick(() =>
            {
                //
                // TODO: Update scene objects.
                //
                // Put time-based updates here. By default this code will run once per frame,
                // but if you change the StepTimer to use a fixed time step this code will
                // run as many times as needed to get to the current step.
                //

#if DRAW_SAMPLE_CONTENT
                // Update scene objects: animate the anchor pulse, refresh floor-plan state.
                floorPlanRenderer.Update(timer);
                anchorRenderer.Update(timer);
                spatialMappingRenderer.Update(timer);
#endif
            });

            if (!canCommitDirect3D11DepthBuffer)
            {
                // On versions of the platform that do not support the CommitDirect3D11DepthBuffer API, we can control
                // image stabilization by setting a focus point with optional plane normal and velocity.
                foreach (var cameraPose in prediction.CameraPoses)
                {
#if DRAW_SAMPLE_CONTENT
                    // The HolographicCameraRenderingParameters class provides access to set
                    // the image stabilization parameters.
                    HolographicCameraRenderingParameters renderingParameters = holographicFrame.GetRenderingParameters(cameraPose);

                    // SetFocusPoint informs the system about a specific point in your scene to
                    // prioritize for image stabilization. The focus point is set independently
                    // for each holographic camera. When setting the focus point, put it on or 
                    // near content that the user is looking at.
                    // In this example, we put the focus point at the center of the sample hologram.
                    // You can also set the relative velocity and facing of the stabilization
                    // plane using overloads of this method.
                    if (stationaryReferenceFrame != null)
                    {
                        renderingParameters.SetFocusPoint(
                            stationaryReferenceFrame.CoordinateSystem,
                            floorPlanWorldCenter
                            );
                    }
#endif
                }
            }

            // The holographic frame will be used to get up-to-date view and projection matrices and
            // to present the swap chain.
            return holographicFrame;
        }

        /// <summary>
        /// Renders the current frame to each holographic display, according to the 
        /// current application and spatial positioning state. Returns true if the 
        /// frame was rendered to at least one display.
        /// </summary>
        public bool Render(HolographicFrame holographicFrame)
        {
            // Don't try to render anything before the first Update.
            if (timer.FrameCount == 0)
            {
                return false;
            }

            //
            // TODO: Add code for pre-pass rendering here.
            //
            // Take care of any tasks that are not specific to an individual holographic
            // camera. This includes anything that doesn't need the final view or projection
            // matrix, such as lighting maps.
            //

            // Up-to-date frame predictions enhance the effectiveness of image stablization and
            // allow more accurate positioning of holograms.
            holographicFrame.UpdateCurrentPrediction();
            HolographicFramePrediction prediction = holographicFrame.CurrentPrediction;

            // Lock the set of holographic camera resources, then draw to each camera
            // in this frame.
            return deviceResources.UseHolographicCameraResources(
                (Dictionary<uint, CameraResources> cameraResourceDictionary) =>
                {
                    bool atLeastOneCameraRendered = false;

                    foreach (var cameraPose in prediction.CameraPoses)
                    {
                        // This represents the device-based resources for a HolographicCamera.
                        CameraResources cameraResources = cameraResourceDictionary[cameraPose.HolographicCamera.Id];

                        // Get the device context.
                        var context = deviceResources.D3DDeviceContext;
                        var renderTargetView = cameraResources.BackBufferRenderTargetView;
                        var depthStencilView = cameraResources.DepthStencilView;

                        // Set render targets to the current holographic camera.
                        context.OutputMerger.SetRenderTargets(depthStencilView, renderTargetView);

                        // Clear the back buffer and depth stencil view.
                        if (canGetHolographicDisplayForCamera &&
                            cameraPose.HolographicCamera.Display.IsOpaque)
                        {
                            SharpDX.Mathematics.Interop.RawColor4 cornflowerBlue = new SharpDX.Mathematics.Interop.RawColor4(0.392156899f, 0.58431375f, 0.929411829f, 1.0f);
                            context.ClearRenderTargetView(renderTargetView, cornflowerBlue);
                        }
                        else
                        {
                            SharpDX.Mathematics.Interop.RawColor4 transparent = new SharpDX.Mathematics.Interop.RawColor4(0.0f, 0.0f, 0.0f, 0.0f);
                            context.ClearRenderTargetView(renderTargetView, transparent);
                        }
                        context.ClearDepthStencilView(
                            depthStencilView,
                            SharpDX.Direct3D11.DepthStencilClearFlags.Depth | SharpDX.Direct3D11.DepthStencilClearFlags.Stencil,
                            1.0f,
                            0);

                        //
                        // TODO: Replace the sample content with your own content.
                        //
                        // Notes regarding holographic content:
                        //    * For drawing, remember that you have the potential to fill twice as many pixels
                        //      in a stereoscopic render target as compared to a non-stereoscopic render target
                        //      of the same resolution. Avoid unnecessary or repeated writes to the same pixel,
                        //      and only draw holograms that the user can see.
                        //    * To help occlude hologram geometry, you can create a depth map using geometry
                        //      data obtained via the surface mapping APIs. You can use this depth map to avoid
                        //      rendering holograms that are intended to be hidden behind tables, walls,
                        //      monitors, and so on.
                        //    * On HolographicDisplays that are transparent, black pixels will appear transparent 
                        //      to the user. On such devices, you should clear the screen to Transparent as shown 
                        //      above. You should still use alpha blending to draw semitransparent holograms. 
                        //


                        // The view and projection matrices for each holographic camera will change
                        // every frame. This function refreshes the data in the constant buffer for
                        // the holographic camera indicated by cameraPose.
                        if (stationaryReferenceFrame != null)
                        {
                            cameraResources.UpdateViewProjectionBuffer(deviceResources, cameraPose, stationaryReferenceFrame.CoordinateSystem);
                        }

                        // Attach the view/projection constant buffer for this camera to the graphics pipeline.
                        bool cameraActive = cameraResources.AttachViewProjectionBuffer(deviceResources);

#if DRAW_SAMPLE_CONTENT
                        // Only render world-locked content when positional tracking is active.
                        if (cameraActive)
                        {
                            // Draw the floor plan overlay, then target markers, then optional room mesh.
                            floorPlanRenderer.Render(holographicFrame);
                            anchorRenderer.Render(holographicFrame);
                            spatialMappingRenderer.Render(holographicFrame);
                            hologramModelRenderer.Render(cameraPose.HolographicCamera.IsStereo);
                            conversationPanelRenderer.Render(cameraPose.HolographicCamera.IsStereo);

                            if (canCommitDirect3D11DepthBuffer)
                            {
                                // On versions of the platform that support the CommitDirect3D11DepthBuffer API, we can
                                // provide the depth buffer to the system, and it will use depth information to stabilize
                                // the image at a per-pixel level.
                                HolographicCameraRenderingParameters renderingParameters = holographicFrame.GetRenderingParameters(cameraPose);
                                SharpDX.Direct3D11.Texture2D depthBuffer = cameraResources.DepthBufferTexture2D;

                                // Direct3D interop APIs are used to provide the buffer to the WinRT API.
                                SharpDX.DXGI.Resource1 depthStencilResource = depthBuffer.QueryInterface<SharpDX.DXGI.Resource1>();
                                SharpDX.DXGI.Surface2 depthDxgiSurface = new SharpDX.DXGI.Surface2(depthStencilResource, 0);
                                IDirect3DSurface depthD3DSurface = InteropStatics.CreateDirect3DSurface(depthDxgiSurface.NativePointer);
                                if (depthD3DSurface != null)
                                {
                                    // Calling CommitDirect3D11DepthBuffer causes the system to queue Direct3D commands to
                                    // read the depth buffer. It will then use that information to stabilize the image as
                                    // the HolographicFrame is presented.
                                    renderingParameters.CommitDirect3D11DepthBuffer(depthD3DSurface);
                                }
                            }
                        }
#endif
                        atLeastOneCameraRendered = true;
                    }

                    return atLeastOneCameraRendered;
                });
        }

        public void SaveAppState()
        {
            //
            // TODO: Insert code here to save your app state.
            //       This method is called when the app is about to suspend.
            //
            //       For example, store information in the SpatialAnchorStore.
            //
        }

        public void LoadAppState()
        {
            //
            // TODO: Insert code here to load your app state.
            //       This method is called when the app resumes.
            //
            //       For example, load information from the SpatialAnchorStore.
            //
        }

        /// <summary>
        /// Receives a validated indoor route from the Hermes planner. The route is
        /// represented through intermediate world-locked targets rather than a
        /// single distant beacon, making direction changes reachable and explicit.
        /// </summary>
        public void SetNavigationRoute(NavigationRoute route)
        {
            activeRoute = route;
            activeWaypointIndex = 0;
            activeGuidanceInstruction = null;
        }

        public void OnPointerPressed()
        {
            this.pointerPressed = true;
        }

        public void ChangeConversationPage(int offset)
        {
            conversationPanelRenderer?.ChangePage(offset);
        }

        public void HandleConversationKey(Windows.System.VirtualKey key)
        {
            switch (key)
            {
                case Windows.System.VirtualKey.Escape: conversationController?.KeyDown(ConversationKey.Escape); break;
                case Windows.System.VirtualKey.F1: conversationController?.KeyDown(ConversationKey.Configure); break;
                case Windows.System.VirtualKey.Back: conversationController?.KeyDown(ConversationKey.Backspace); break;
                case Windows.System.VirtualKey.Enter: conversationController?.KeyDown(ConversationKey.Enter); break;
                case Windows.System.VirtualKey.F3: conversationController?.KeyDown(ConversationKey.Photo); break;
                case Windows.System.VirtualKey.F4: conversationController?.KeyDown(ConversationKey.Voice); break;
                case Windows.System.VirtualKey.F2: conversationController?.KeyDown(ConversationKey.ToggleImage); break;
                case Windows.System.VirtualKey.F5: conversationController?.KeyDown(ConversationKey.Pair); break;
                case Windows.System.VirtualKey.F6: conversationController?.KeyDown(ConversationKey.CheckPairing); break;
                case Windows.System.VirtualKey.F7: conversationController?.KeyDown(ConversationKey.RemoveHologram); break;
                case Windows.System.VirtualKey.F8: conversationController?.KeyDown(ConversationKey.ContinuousVoice); break;
                case Windows.System.VirtualKey.F9: conversationController?.KeyDown(ConversationKey.Stop); break;
                case Windows.System.VirtualKey.F10: conversationController?.KeyDown(ConversationKey.Coverage); break;
            }
        }

        public void HandleConversationCharacter(uint character)
        {
            conversationController?.CharacterReceived(character);
        }

        public void HandleWindowCharacter(uint character)
        {
            HandleConversationCharacter(character);
        }

        public void HandleWindowKey(Windows.System.VirtualKey key)
        {
            HandleConversationKey(key);
        }

        public void CancelConversation()
        {
            conversationController?.Cancel();
        }

        public void ShowConversationText(string text)
        {
            pendingConversationUiActions.Enqueue(() =>
            {
                conversationPanelRenderer?.SetText(text);
#if TDLIB
                textEntryPanel?.SetPrompt(text);
#endif
            });
        }

        public void ShowTelegramConversation(string title, string instructions, IList<TelegramMessagePreview> messages)
        {
            pendingConversationUiActions.Enqueue(() =>
                conversationPanelRenderer?.SetConversation(title, instructions, messages));
        }

        public void UpdateConversation()
        {
#if DRAW_SAMPLE_CONTENT
            conversationController?.Update();
            ApplyPendingTextEntryPanelUpdates();
            ApplyPendingConversationUiActions();
#endif
        }

        private void ApplyPendingConversationUiActions()
        {
            Action update;
            while (pendingConversationUiActions.TryDequeue(out update))
                update();
        }

        private void ApplyPendingTextEntryPanelUpdates()
        {
            Action update;
            while (pendingTextEntryPanelUpdates.TryDequeue(out update))
            {
                try
                {
                    update();
                }
                catch (Exception ex)
                {
                    ReportTextEntryPanelFailure("Apply queued input panel update", ex);
                }
            }
        }

        private void ReportTextEntryPanelFailure(string operation, Exception exception)
        {
            AppLogger.Error("InputPanel", operation, exception);
            Debug.WriteLine("HoloLens text-entry panel update failed during " +
                operation + ": " + exception);
            ShowConversationText("HoloLens keyboard failed during " + operation + " (" + exception.GetType().Name +
                ", HRESULT 0x" + exception.HResult.ToString("X8") + "): " + exception.Message);
        }

        private async void InitializeConversationPanel()
        {
            try
            {
                await conversationPanelRenderer.InitializeAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Conversation panel initialization failed: " + ex.Message);
            }
        }

        private async void InitializeHologramModelRenderer()
        {
            try
            {
                await hologramModelRenderer.CreateDeviceDependentResourcesAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Hologram model renderer initialization failed: " + ex.Message);
                ShowConversationText("3D hologram rendering is unavailable.");
            }
        }

        private void ConfigureRoomMapCapture()
        {
            if (roomMapCapture == null) return;
            roomMapCapture.StationaryFrame = stationaryReferenceFrame;
            roomMapCapture.FrameId = currentFrameId;
        }

        private void PlacePendingHolograms(HeadPose headPose)
        {
            if (hologramModelRenderer == null) return;
            bool remove;
            while (pendingHologramRemovals.TryDequeue(out remove))
                hologramModelRenderer.RemoveLatest();
            HologramPackage package;
            while (pendingHologramPackages.TryDequeue(out package))
            {
                try
                {
                    if (package.IsRoomMap)
                    {
                        if (currentFrameId == null ||
                            !roomMapStore.TrySetPackage(package, currentFrameId))
                        {
                            ShowConversationText("This room map was captured in a different session and was not activated.");
                        }
                        continue;
                    }
                    if (!hologramModelRenderer.AddModel(package, headPose))
                        ShowConversationText("The hologram could not be placed from the current head pose.");
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("Hologram model could not be placed: " + ex.GetType().Name);
                    ShowConversationText("The hologram could not be placed: " + ex.Message);
                }
            }
        }

        /// <summary>
        /// Notifies renderers that device resources need to be released.
        /// </summary>
        public void OnDeviceLost(Object sender, EventArgs e)
        {
#if DRAW_SAMPLE_CONTENT
            floorPlanRenderer?.ReleaseDeviceDependentResources();
            anchorRenderer?.ReleaseDeviceDependentResources();
            spatialMappingRenderer?.ReleaseDeviceDependentResources();
            hologramModelRenderer?.ReleaseDeviceDependentResources();
            conversationPanelRenderer?.ReleaseDeviceResources();
#endif
        }

        /// <summary>
        /// Notifies renderers that device resources may now be recreated.
        /// </summary>
        public void OnDeviceRestored(Object sender, EventArgs e)
        {
#if DRAW_SAMPLE_CONTENT
            floorPlanRenderer?.CreateDeviceDependentResourcesAsync();
            anchorRenderer?.CreateDeviceDependentResourcesAsync();
            spatialMappingRenderer?.CreateDeviceDependentResourcesAsync();
            if (hologramModelRenderer != null) InitializeHologramModelRenderer();
            if (conversationPanelRenderer != null) InitializeConversationPanel();
#endif
        }

        /// <summary>
        /// Update the floor plan state used for rendering.
        /// </summary>
        private void UpdateFloorPlanState(SpatialPointerPose headPose, float compassHeading)
        {
            // By default the floor plan is anchored at the stationary reference frame origin.
            // In a full app this would come from CalibrationService / AnchorStoreService.
            if (!floorPlanTransformValid && activeFloorPlan != null)
            {
                // Place the floor plan at the origin, rotated by the floor plan's north rotation.
                floorPlanTransform = new AffineFloorPlanTransform
                {
                    Scale = 1f,
                    RotationRadians = activeFloorPlan.NorthRotationDegrees * ((float)Math.PI / 180f),
                    Translation = floorPlanWorldCenter
                };
                floorPlanTransformValid = true;
            }
        }

        /// <summary>
        /// Converts head position and facing into calibrated plan coordinates,
        /// then drives redundant visual and spoken guidance from one shared decision.
        /// </summary>
        private void UpdateAccessibleGuidance(SpatialPointerPose headPose)
        {
            if (activeRoute == null || activeWaypointIndex >= activeRoute.Waypoints.Count)
                return;

            var trackingActive = spatialLocator != null &&
                                 spatialLocator.Locatability == SpatialLocatability.PositionalTrackingActive;
            var userPlanPosition = new PlanPoint(0.0, 0.0);
            var headingRadians = 0.0;

            if (trackingActive && floorPlanTransformValid && headPose != null)
            {
                var userWorldPosition = headPose.Head.Position;
                userPlanPosition = ToPlanPoint(floorPlanTransform.MapWorldPointToImage(userWorldPosition));
                var forwardProbe = userWorldPosition + headPose.Head.ForwardDirection;
                var forwardPlanPosition = ToPlanPoint(floorPlanTransform.MapWorldPointToImage(forwardProbe));
                headingRadians = Math.Atan2(
                    forwardPlanPosition.Y - userPlanPosition.Y,
                    forwardPlanPosition.X - userPlanPosition.X);
            }

            activeGuidanceInstruction = AccessibleGuidanceEngine.Evaluate(
                activeRoute,
                activeWaypointIndex,
                userPlanPosition,
                headingRadians,
                Math.Max(0.0001, floorPlanTransform.Scale),
                trackingActive,
                floorPlanTransformValid);

            if (activeGuidanceInstruction.IsMovementSafe && floorPlanTransformValid)
            {
                var target = floorPlanTransform.MapImagePointToWorld(
                    new Point(activeGuidanceInstruction.Waypoint.Location.X, activeGuidanceInstruction.Waypoint.Location.Y));
                anchorRenderer.SetTarget(target, activeGuidanceInstruction.Waypoint.Label);
                anchorRenderer.ApplyGuidance(activeGuidanceInstruction);
            }
            else
            {
                anchorRenderer.SetInvisible();
            }

            var urgent = activeGuidanceInstruction.State == GuidanceState.Unavailable ||
                         activeGuidanceInstruction.State == GuidanceState.CalibrationRequired ||
                         activeGuidanceInstruction.State == GuidanceState.Arrived;
            var announcement = guidanceFeedbackService?.AnnounceIfChangedAsync(
                activeGuidanceInstruction.SpokenPrompt,
                urgent);

            if (activeGuidanceInstruction.ShouldAdvanceWaypoint)
            {
                activeWaypointIndex++;
            }
        }

        private static PlanPoint ToPlanPoint(Point point)
        {
            return new PlanPoint(point.X, point.Y);
        }

        void OnLocatabilityChanged(SpatialLocator sender, Object args)
        {
            switch (sender.Locatability)
            {
                case SpatialLocatability.Unavailable:
                    // Holograms cannot be rendered.
                    {
                        String message = "Warning! Positional tracking is " + sender.Locatability + ".";
                        Debug.WriteLine(message);
                    }
                    break;

                // In the following three cases, it is still possible to place holograms using a
                // SpatialLocatorAttachedFrameOfReference.
                case SpatialLocatability.PositionalTrackingActivating:
                // The system is preparing to use positional tracking.

                case SpatialLocatability.OrientationOnly:
                // Positional tracking has not been activated.

                case SpatialLocatability.PositionalTrackingInhibited:
                    // Positional tracking is temporarily inhibited. User action may be required
                    // in order to restore positional tracking.
                    break;

                case SpatialLocatability.PositionalTrackingActive:
                    // Positional tracking is active. World-locked content can be rendered.
                    break;
            }
        }

        public void OnCameraAdded(
            HolographicSpace sender,
            HolographicSpaceCameraAddedEventArgs args
            )
        {
            Deferral deferral = args.GetDeferral();
            HolographicCamera holographicCamera = args.Camera;

            Task task1 = new Task(() =>
            {
                //
                // TODO: Allocate resources for the new camera and load any content specific to
                //       that camera. Note that the render target size (in pixels) is a property
                //       of the HolographicCamera object, and can be used to create off-screen
                //       render targets that match the resolution of the HolographicCamera.
                //

                // Create device-based resources for the holographic camera and add it to the list of
                // cameras used for updates and rendering. Notes:
                //   * Since this function may be called at any time, the AddHolographicCamera function
                //     waits until it can get a lock on the set of holographic camera resources before
                //     adding the new camera. At 60 frames per second this wait should not take long.
                //   * A subsequent Update will take the back buffer from the RenderingParameters of this
                //     camera's CameraPose and use it to create the ID3D11RenderTargetView for this camera.
                //     Content can then be rendered for the HolographicCamera.
                deviceResources.AddHolographicCamera(holographicCamera);

                // Holographic frame predictions will not include any information about this camera until
                // the deferral is completed.
                deferral.Complete();
            });
            task1.Start();
        }

        public void OnCameraRemoved(
            HolographicSpace sender,
            HolographicSpaceCameraRemovedEventArgs args
            )
        {
            Task task2 = new Task(() =>
            {
                //
                // TODO: Asynchronously unload or deactivate content resources (not back buffer 
                //       resources) that are specific only to the camera that was removed.
                //
            });
            task2.Start();

            // Before letting this callback return, ensure that all references to the back buffer 
            // are released.
            // Since this function may be called at any time, the RemoveHolographicCamera function
            // waits until it can get a lock on the set of holographic camera resources before
            // deallocating resources for this camera. At 60 frames per second this wait should
            // not take long.
            deviceResources.RemoveHolographicCamera(args.Camera);
        }

        public void OnGamepadAdded(Object o, Gamepad args)
        {
            foreach (var gamepadWithButtonState in gamepads)
            {
                if (args == gamepadWithButtonState.gamepad)
                {
                    // This gamepad is already in the list.
                    return;
                }
            }

            gamepads.Add(new GamepadWithButtonState(args, false));
        }

        public void OnGamepadRemoved(Object o, Gamepad args)
        {
            foreach (var gamepadWithButtonState in gamepads)
            {
                if (args == gamepadWithButtonState.gamepad)
                {
                    // This gamepad is in the list; remove it.
                    gamepads.Remove(gamepadWithButtonState);
                    return;
                }
            }
        }

        void OnHolographicDisplayIsAvailableChanged(Object o, Object args)
        {
            // Get the spatial locator for the default HolographicDisplay, if one is available.
            SpatialLocator spatialLocator = null;
            if (canGetDefaultHolographicDisplay)
            {
                HolographicDisplay defaultHolographicDisplay = HolographicDisplay.GetDefault();
                if (defaultHolographicDisplay != null)
                {
                    spatialLocator = defaultHolographicDisplay.SpatialLocator;
                }
            }
            else
            {
                spatialLocator = SpatialLocator.GetDefault();
            }

            if (this.spatialLocator != spatialLocator)
            {
                // If the spatial locator is disconnected or replaced, we should discard any state that was
                // based on it.
                if (this.spatialLocator != null)
                {
                    this.spatialLocator.LocatabilityChanged -= this.OnLocatabilityChanged;
                    this.spatialLocator = null;
                }

                this.stationaryReferenceFrame = null;
                currentFrameId = null;
                ConfigureRoomMapCapture();
                conversationPanelRenderer?.ResetPlacement();

                if (spatialLocator != null)
                {
                    // Use the SpatialLocator from the default HolographicDisplay to track the motion of the device.
                    this.spatialLocator = spatialLocator;

                    // Respond to changes in the positional tracking state.
                    this.spatialLocator.LocatabilityChanged += this.OnLocatabilityChanged;

                    // The simplest way to render world-locked holograms is to create a stationary reference frame
                    // based on a SpatialLocator. This is roughly analogous to creating a "world" coordinate system
                    // with the origin placed at the device's position as the app is launched.
                    this.stationaryReferenceFrame = this.spatialLocator.CreateStationaryFrameOfReferenceAtCurrentLocation();
                    currentFrameId = Guid.NewGuid().ToString("N");
                    ConfigureRoomMapCapture();
                }
            }
        }
    }
}