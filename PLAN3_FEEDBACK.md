# **Analysis of PLAN3 Remaining Work**

My assessment is that the project has reached an important milestone: **the basic model-receiving and rendering pipeline exists, but the end-to-end HoloLens experience has not yet been demonstrated.**

I would not start implementing all five phases immediately. There are some dependencies and architectural decisions worth resolving first, particularly around Telegram, Hermes scene-control tools, and spatial placement.

There is also an important distinction between passing a build and having a working HoloLens application. The report correctly identifies that the current build results do not establish that Telegram sign-in, downloads, model rendering or spatial tracking work on the actual headset.

## **1. Assessment of the current baseline**

## **Implementation status**

**Package receiver and validation**

Implemented

ZIP validation, manifest, checksum, geometry bounds and GLB parsing.

**Direct3D model rendering**

Implemented

Multiple models, initial front placement and latest-model deletion.

**Hermes generation and Telegram delivery**

Not verified

No complete generator-to-headset demonstration.

**Independent hologram management**

Partial

No persistent IDs, arbitrary selection or independent manipulation.

**Spatial placement**

Not implemented

Spatial mesh acquisition, surface detection and placement workflow.

**Persistence**

Not implemented

No persistent model-to-anchor association and restoration workflow.

**Hermes scene-control integration**

Not implemented

No authenticated command protocol or MCP integration.

The strongest part of the current implementation is its decision to keep package validation independent of the HoloLens-specific renderer.

That is important because it allows much of the file-handling logic to be tested on ordinary Windows and Linux development machines without requiring HoloLens hardware.

### **One repository/documentation discrepancy**

I also checked the publicly accessible `main` branch of [HololensHermes](https://github.com/turbolego/HololensHermes?utm_source=chatgpt.com).

There is a documentation inconsistency: the current repository overview describes the direct TDLib implementation, while the linked `README.md` and `AGENT_INTERFACE_PLAN.md` still describe an older relay-oriented implementation. I could not independently locate `PLAN3.md` at the repository root.

This does not invalidate your new remaining-work report; it means the report may describe newer local changes or a working branch that the public documentation has not caught up with. The documentation should be reconciled before using the public repository as the definitive implementation record.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://github.com\&sz=32)

turbolego/HololensHermes · GitHub+2



## **2. The five most important architectural decisions**

Before proceeding, I would make these decisions explicit in PLAN3.

### **Decision A: Do not introduce another Hermes gateway**

Your existing architecture has a clear advantage: HoloLens signs into Telegram using TDLib and communicates with the existing Hermes bot.

Keep that architecture.

The responsibilities should be:

| Component | Responsibility                                                   |
| --------- | ---------------------------------------------------------------- |
| Hermes    | Understand requests, generate models and decide scene operations |
| Telegram  | Existing conversation and model delivery                         |
| TDLib     | Receive documents and structured control messages                |
| HoloLens  | Validate, render and manipulate holograms                        |
| MCP       | Give Hermes explicit scene-management tools                      |

This also means there are potentially two communication paths that need to be distinguished:

- **Asset delivery:** Hermes sends a ZIP attachment containing a GLB.
- **Scene control:** Hermes instructs the running application to move, rotate, create or remove an existing hologram.

The second is not automatically solved by implementing the first.

I would investigate using the existing Telegram conversation for both, rather than introducing another gateway or an unrelated messaging system.

### **Decision B: Separate Hermes model generation from hologram instantiation**

This distinction should be reflected in the tool contract.

For example:

**Asset-generation workflow**

```
User request
    |
    v
Hermes interprets request
    |
    v
3D generator creates GLB
    |
    v
Hermes packages and sends GLB
    |
    v
HoloLens receives and validates asset
```

**Scene-management workflow**

```
Hermes calls create_hologram
    |
    v
HoloLens loads cached asset
    |
    v
Creates a hologram instance
    |
    v
Returns operation result
```

In other words, `create_hologram` should not necessarily generate a new 3D model. It should instantiate an already received asset.

I would define the functions as:

| Tool                  | Responsibility                                  |
| --------------------- | ----------------------------------------------- |
| `create_hologram`     | Instantiate a received asset using its asset ID |
| `move_hologram`       | Change an instance's position                   |
| `rotate_hologram`     | Change orientation                              |
| `scale_hologram`      | Change dimensions                               |
| `remove_hologram`     | Remove a particular instance                    |
| `list_holograms`      | Return models currently displayed               |
| `get_hologram_status` | Return rendering and placement status           |

This separation allows Hermes to reuse the same 3D model multiple times without regenerating or transferring it.

### **Decision C: Establish how MCP commands reach the headset**

This is the biggest unresolved architectural question in PLAN3.

Hermes supports external MCP servers, and its Telegram platform can use configured MCP toolsets. That means there is no reason to replace the existing Telegram channel with a different Hermes interface.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://github.com\&sz=32)

GitHub+1



However, an MCP server running on the Hermes host does not automatically have access to the HoloLens application's in-memory scene.

There are two options.

**Option 1: Telegram-only control**

Hermes sends structured control messages into the existing Telegram conversation. TDLib interprets them as scene operations.

Minimum additional infrastructure

Advantages: reuses the existing communication channel and requires no second network connection.

Disadvantages: command/acknowledgement correlation is awkward. Telegram is asynchronous, and the MCP operation needs a reliable way to know whether the headset actually executed the command. The Hermes gateway already owns the bot's incoming update stream, so a separate MCP process should not attempt to poll the same bot independently.

This is possible, but requires integration with the existing Telegram channel's message handling.

**Option 2: Telegram + small device-control connection**

Keep Telegram for conversation and file delivery, but let the HoloLens maintain an authenticated outbound WebSocket connection to a small scene-control service running alongside the MCP server.

My recommendation

Advantages:

- Immediate command delivery.
- Explicit operation acknowledgements.
- Real-time scene status.
- Better disconnect and reconnection handling.
- No additional Hermes gateway or Telegram bot.

Disadvantages: requires a network connection between HoloLens and the Hermes host, including device authentication and a secure transport.

The second design is more reliable for real-time scene manipulation.

The architecture would look like this:

**Hermes Agent**

Natural-language interpretation and configured MCP tools.

MCP tool calls

**HoloLens MCP / scene-control service**

Maintains the device connection, validates requests and tracks operations.

Authenticated WebSocket

**HololensHermes**

TDLib, model manager, rendering engine and spatial placement.

Telegram remains the existing conversation and GLB file-delivery channel.

Importantly, this is not a replacement for your existing Telegram architecture. It is a dedicated device-control channel.

For the first implementation, the MCP server could itself host the WebSocket listener, avoiding another standalone backend service.

I would make the tool response wait for a device acknowledgement, subject to a bounded timeout. A successful network send must not be reported to Hermes as a successful hologram operation.

### **Decision D: Define the supported GLB profile**

Your current implementation deliberately supports only a subset of GLB 2.0. That is a sensible choice for HoloLens 1.

I would document the first supported profile explicitly:

| GLB feature                    | Initial policy                               |
| ------------------------------ | -------------------------------------------- |
| GLB 2.0                        | Supported                                    |
| Embedded binary geometry       | Supported                                    |
| Triangle primitives            | Supported                                    |
| Uncompressed vertex/index data | Supported                                    |
| 16-bit indices                 | Supported                                    |
| Draco                          | Reject with clear error                      |
| Meshopt                        | Reject with clear error                      |
| Textures                       | Defer                                        |
| Complex node transforms        | Require pre-baked transforms                 |
| Skeletal animation             | Defer                                        |
| Multiple meshes                | Test and support only within existing bounds |

This is particularly important when integrating Meshy or Tripo. A successful model-generation task does not guarantee that its output is compatible with your renderer.

The Hermes-side packaging step should therefore perform compatibility validation before sending the model.

### **Decision E: Treat spatial anchors as committed placement, not moving objects**

Microsoft's spatial-anchor guidance makes an important distinction: a spatial anchor is intended to remain fixed once created. It is not the ideal mechanism for continuously moving an object.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://learn.microsoft.com\&sz=32)

Microsoft Learn+1



My proposed workflow:

1. Create a temporary placement preview.
2. Allow the user to move and rotate the preview.
3. Confirm placement.
4. Create a spatial anchor at the confirmed location.
5. Position the hologram relative to the anchor.
6. When the user moves the hologram to a new permanent location, create a replacement anchor and update the association.

This is more appropriate than attempting to continuously move a committed spatial anchor.

## **3. Revised implementation order**

I would make a small adjustment to the PLAN3 sequence. The phases can remain, but the individual tasks should be prioritized differently.

Priority 0

**Establish a trustworthy baseline**

- Reconcile README, AGENT_INTERFACE_PLAN and PLAN3.
- Identify the commit containing the new GLB receiver.
- Record the exact Debug/Release build results.
- Confirm which tests run against real implementation code.
- Establish a dedicated Telegram test conversation and device test procedure.

Deliverable: documented, reproducible baseline.

Priority 1

**Complete Phase 1 on actual hardware**

Do not start with Meshy or Tripo.

First have Hermes generate a cube using a small deterministic procedural generator. Package the resulting GLB using the existing manifest format.

Then:

- Send the ZIP through the existing Hermes Telegram bot.
- Receive it through the signed-in TDLib client.
- Verify checksum and package validation.
- Display the cube in front of the user.
- Confirm that it actually appears on HoloLens 1.

After that works, integrate one AI generation provider.

Deliverable: first genuine Hermes-to-HoloLens hologram.

**Priority 2**\
**Implement the hologram manager**

- Stable asset IDs and instance IDs.
- Multiple model instances.
- Independent position, rotation and scale.
- Selection, movement and deletion.
- Delete all.
- Model package caching.
- Geometry and resource limits.

Extract reusable functionality from HololensIKEA without importing unnecessary application-specific code.

Deliverable: multiple independently controllable models.

**Priority 3**\
**Implement real-world placement and persistence**

- Spatial-perception capability and permissions.
- Live spatial mesh acquisition.
- Gaze-ray intersection.
- Horizontal surface detection.
- Placement preview.
- Air-tap confirmation.
- Manipulation handles.
- Persistent spatial anchors.
- Model restoration and recovery.

Deliverable: a hologram stays at its real-world placement across an application restart.

**Priority 4**\
**Implement MCP scene control**

- Define the versioned command protocol.
- Implement the headset connection.
- Implement device pairing and authentication.
- Register MCP tools in Hermes.
- Implement command correlation and acknowledgements.
- Connect commands to the hologram manager.
- Test disconnection, reconnection and rejected operations.

Deliverable: Hermes can manipulate holograms using natural language.

**Priority 5**\
**Advanced generation and visual quality**

- Realistic AI models.
- Image-to-3D.
- Texture loading and rendering.
- Procedural Blender models.
- Model previews and optimization.
- Optional animations.

Deliverable: richer holograms within documented HoloLens performance limits.

## **4. Detailed analysis of the remaining technical work**

### **Phase 1: The most important immediate milestone**

The package reader is already implemented, so I would avoid changing it until the real device test identifies a problem.

One issue to address before connecting an AI generation provider is compatibility.

A generator can return a technically valid GLB that your current renderer cannot display.

I would add a small Hermes-side model preparation script:

```
generated.glb
    |
    v
Validate GLB 2.0
    |
    v
Check geometry and extensions
    |
    v
Check dimensions and coordinate system
    |
    v
Generate PLAN3 manifest
    |
    v
Calculate SHA-256
    |
    v
Create ZIP package
    |
    v
Send through Telegram
```

It should reject unsupported features before the headset receives the file.

**My suggested acceptance tests:**

| Test                             | Expected outcome                    |
| -------------------------------- | ----------------------------------- |
| Procedurally generated cube      | Renders                             |
| Generated chair without textures | Renders                             |
| Invalid checksum                 | Rejected                            |
| Invalid ZIP                      | Rejected                            |
| Draco geometry                   | Rejected with useful error          |
| Oversized model                  | Rejected                            |
| Duplicate asset delivery         | No accidental duplicate cache entry |

Once the cube works on the headset, integrate Meshy or Tripo.

I would not spend time evaluating multiple generation providers before establishing that the existing pipeline actually works on HoloLens.

### **Phase 2: Model manager**

I would make one important architectural distinction when extracting functionality from HololensIKEA.

Separate the model system into three layers:

**AssetManager**

Handles ZIP packages, GLB files, caching, validation and asset identities.

**HologramSceneManager**

Handles model instances, transformations, selection, deletion and scene state.

**Direct3DModelRenderer**

Handles vertex buffers, index buffers, GPU resources and rendering.

This separation has several advantages.

An asset can be loaded once and displayed multiple times. Each instance can have independent transformations.

For example:

```
{
  "assetId": "chair-001",
  "instances": [
    {
      "instanceId": "chair-left",
      "position": [1.0, 0.0, 1.5],
      "rotation": [0.0, 0.0, 0.0],
      "scale": [1.0, 1.0, 1.0]
    },
    {
      "instanceId": "chair-right",
      "position": [-1.0, 0.0, 1.5],
      "rotation": [0.0, 180.0, 0.0],
      "scale": [1.0, 1.0, 1.0]
    }
  ]
}
```

The exact coordinate conventions need to be standardized before exposing these transformations to Hermes.

I would also make sure that:

- GLB parsing happens outside the rendering loop.
- GPU resource creation and disposal happen in the correct Direct3D lifecycle.
- Repeated instances share immutable mesh data.
- Model cache entries are content-addressed using their SHA-256 hash.
- Restoring a model does not require downloading its asset again.

**Important:** Do not blindly copy the entire IKEA renderer into HololensHermes. Extract the minimum compatible functionality. The older UWP/.NET Native and SharpDX dependencies make unnecessary library changes risky.

### **Phase 3: Spatial placement**

This phase deserves more attention than the checklist currently gives it.

HoloLens 1 spatial mapping is fully suitable for this application. Microsoft documents spatial mapping support on first-generation HoloLens and describes the surface meshes as triangle geometry tied to world-locked coordinate systems.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://learn.microsoft.com\&sz=32)

Microsoft Learn+1



However, there is no magical API that simply returns:

```
Surface detected: Desk
Position: X,Y,Z
```

You must interpret the mesh.

I recommend implementing placement in this order:

**1. Spatial mesh acquisition**

[Unity - Manual:  HoloLens Spatial Mapping](https://images.openai.com/static-rsc-4/Q9m_Wqyhc5COrdXiWK3tEaBU0f5byvajLQrkp1O_qf5iuGlQJvGa2l2WuqoSN-ziuykPUHbfg0fZ-3_GUUIZnOHr2RFk3MBo7YVwt7DxJ0vrwLyXEdGzp8KKfoGDkOYhCVAKKb0AEv3zbSzkv0fEk6JTskqqTPber7fiNtxqkWM?purpose=inline)

[docs.unity3d.com](https://docs.unity3d.com/2018.3/Documentation/Manual/SpatialMapping.html?utm_source=chatgpt.com)

Obtain current spatial surfaces through `SpatialSurfaceObserver`, including updates and removed surfaces.

**2. Gaze ray intersection**

[AR Pointer: Advanced Ray-Casting Interface Using Laser Pointer Metaphor for Object Manipulation in 3D Augmented Reality Environment | MDPI](https://images.openai.com/static-rsc-4/mj1d_37jhV4FZ8j0HZOUFWCknzybSBGcSInq8ohbwHLLwdrULjgGEvkRKSo6Swp-VQZFxQaxNDaxq_wZ14cQgsiG_eWYw9coWV-rQp7upfWqEl9EuDJ53zCSoAjBqcoBfu5_sZIeKNTmpwxI4vctPMoS0_J7J8rCJFYOUoHS7Ew?purpose=inline)

[mdpi.com](https://www.mdpi.com/2076-3417/9/15/3078?utm_source=chatgpt.com)

Cast a ray from the headset's head-gaze direction and find intersections with the spatial mesh.

**3. Horizontal surface classification**

[About Kiui - Jiaxiang Tang - 唐嘉祥](https://images.openai.com/static-rsc-4/Dr98iqk-fFfiNRBQGsI5a8Xe0g0FbNE_y9dSkN-k2qVAC1CuN93ZxsJAgxCJnn0qh_21_Cmkd500F9oT8Txxs5EivZlPykqmcL8Fw86jboyu3wGC1TJl3dtOn61o8ykJB2FIPF_R8WMawIZrD8j7hPxIryqLsFIgY-EP0eqBRRU?purpose=inline)

[me.kiui.moe](https://me.kiui.moe/?utm_source=chatgpt.com)

Examine triangle normals and fit candidate planes to determine whether the selected surface is sufficiently horizontal.

**4. Placement preview**

[Design a Room Layout with Holographic Furniture Using HoloPlanner << HoloLens :: Next Reality](https://images.openai.com/static-rsc-4/6YWblKc5tuI7k8T2Z3FU7BwoX3mAYS9YVb679jaltgYOSQlmNzO6LpFEmJvvMMejxG6iz6aauaQmYgEN9ZgZgn8EQia3xfDJkcdc5-2luCgE361omW9bIkvTNi9ozcFYbVQHvbuIoDY5oCL78NA5VfPOMlG8-IubJKxpFHlEqkM?purpose=inline)

[hololens.reality.news](https://hololens.reality.news/news/design-room-layout-with-holographic-furniture-using-holoplanner-0172533/?utm_source=chatgpt.com)

Show the object aligned with the surface, including its bounding footprint.

**5. Confirmation and anchoring**

[Case study - Building HoloSketch, a spatial layout and UX sketching app for HoloLens - Mixed Reality | Microsoft Learn](https://images.openai.com/static-rsc-4/JlyUhyzZEppMKtTqtIhjlPoCLvAAXePRC_SnefTIGOXit2VNNUfkd1nVCp-nuuULaVa2m63WuvK_VqILvNT5lZgqsehAT1G7sdeTa64rP_9U0VKnfY7-gF92pTphHwCuUTdahBAK6VwovVHo_ZxLnEhcOxHNB11Mk2EVW8UGC48?purpose=inline)

[learn.microsoft.com](https://learn.microsoft.com/th-th/windows/mixed-reality/out-of-scope/case-study-building-holosketch%2C-a-spatial-layout-and-ux-sketching-app-for-hololens?utm_source=chatgpt.com)

Require air-tap confirmation and create a spatial anchor.

There are two particularly important implementation details.

**Surface updates:** Spatial mapping is dynamic. Surfaces can be updated, added or removed as the system improves its understanding of the room. Do not build a one-time mesh snapshot and assume that it remains authoritative.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://learn.microsoft.com\&sz=32)

Microsoft Learn+1



**Anchor restoration:** Microsoft's guidance recommends creating local anchors for independently placed holograms and keeping anchored content close to its anchor origin. The documented three-metre guideline is especially relevant when deciding how to organize multiple holograms.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://learn.microsoft.com\&sz=32)

Microsoft Learn



For your application, I would initially use one anchor per independently placed model, with shared anchors only for intentionally rigid groups.

Restoration should distinguish three states:

- Anchor successfully restored.
- Anchor temporarily unavailable because spatial tracking is not ready.
- Anchor permanently unavailable or invalid.

The second situation should trigger a retry or user-visible recovery screen, never automatic front placement.

### **Phase 4: MCP implementation**

I would not implement the MCP server before the model manager has stable asset and instance identities.

Otherwise, you risk building a tool contract around functionality that subsequently changes.

The command protocol should be versioned from the beginning.

For example:

```
{
  "protocolVersion": 1,
  "operationId": "f7c9a124-...",
  "deviceId": "hololens-001",
  "operation": "move_hologram",
  "instanceId": "chair-left",
  "parameters": {
    "position": [0.2, 0.0, 0.0],
    "coordinateFrame": "world",
    "relative": true
  }
}
```

And the response:

```
{
  "protocolVersion": 1,
  "operationId": "f7c9a124-...",
  "status": "success",
  "instanceId": "chair-left"
}
```

I would support these statuses:

`queued`, `executing`, `success`, `rejected`, `failed`, `timeout`.

This matters because model downloads, rendering and spatial placement do not necessarily finish at the same time.

The MCP implementation should also handle:

- Device unavailable.
- Device disconnected during an operation.
- Duplicate operation IDs.
- Invalid asset or instance IDs.
- Unsupported transformations.
- Placement rejected by the user.
- Model not yet downloaded.
- Timeout waiting for the headset.

**Hermes-side configuration:** Modern Hermes supports configured MCP servers and dynamically exposes their tools through MCP toolsets. The Telegram platform's toolset configuration must include the new server. Verify this against the actual Hermes version you deploy rather than assuming the default configuration enables every external server.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://github.com\&sz=32)

GitHub+1



### **Phase 5: What I would deliberately defer**

I would not make advanced graphics part of the initial completion milestone.

In particular:

| Feature                      | Recommendation               |
| ---------------------------- | ---------------------------- |
| Untextured models            | Required immediately         |
| PBR textures                 | After stable basic rendering |
| Image-to-3D                  | After text-to-3D works       |
| Blender generation           | Useful additional backend    |
| Progressive model refinement | Optional                     |
| Skeletal animations          | Defer                        |
| Real-time animation playback | Not required                 |

There is little value in generating detailed, textured 3D objects if the HoloLens cannot reliably render even a simple chair.

## **5. Important omissions I would add to the checklist**

The report is good, but I would add six explicit tasks.

| Missing item                                                  | Why it matters                                            | Priority |
| ------------------------------------------------------------- | --------------------------------------------------------- | -------- |
| Verify TDLib sign-in and Telegram account operation on device | Entire delivery chain depends on it                       | Critical |
| Verify sender identity for model attachments                  | A valid ZIP and checksum do not prove that Hermes sent it | High     |
| Test duplicate and interrupted downloads                      | Prevent partial packages and duplicate holograms          | High     |
| Define coordinate conventions and units                       | Avoid incorrectly positioned or scaled models             | High     |
| Define resource budgets on HoloLens                           | Avoid memory pressure and rendering stalls                | High     |
| Define device-control connection and pairing                  | Required for reliable MCP operations                      | High     |

The sender verification is particularly important.

The HoloLens should only accept model packages from the expected Hermes bot in the selected private conversation. The Telegram sender identity, manifest validation and checksum should work together.

SHA-256 verifies file integrity; it does not authenticate who sent the file.

I would also add measurements for actual rendering performance, rather than relying exclusively on geometry limits. A model that parses successfully can still overload the headset when several instances are displayed.

## **6. Revised completion criteria**

I would tighten the acceptance criteria to make completion objectively measurable.

| Phase | Required proof                                                                               |
| ----- | -------------------------------------------------------------------------------------------- |
| 1     | Hermes generates and sends a model; HoloLens downloads and renders it                        |
| 2     | Multiple assets and instances can be managed independently                                   |
| 3     | Models can be placed on mapped surfaces, manipulated and restored                            |
| 4     | Hermes successfully controls a running HoloLens through MCP, with execution acknowledgements |
| 5     | Chosen advanced features have documented compatibility, limits and tests                     |

For Phase 3, the important demonstration is:

1. Ask Hermes to create a chair.
2. Receive and display it.
3. Place it on a real desk.
4. Confirm its placement.
5. Restart HololensHermes.
6. Restore it at the same physical location.

For Phase 4:

1. Ask Hermes to move the chair.
2. Hermes invokes the MCP tool.
3. HoloLens executes the movement.
4. HoloLens returns an acknowledgement.
5. Hermes confirms that the operation succeeded.

This tests the actual functionality rather than merely proving that an MCP server starts.

## **7. My recommended immediate next steps**

I would make the following the next development milestone:

**PLAN3 Milestone 1**

Next milestone

# **First AI-generated hologram on HoloLens 1**

Complete Phase 1 before beginning the larger refactoring work.

0 of 9 completed

0%

Reconcile current repository files and document the correct implementation baseline.

Verify TDLib sign-in using the actual HoloLens application.

Create a deterministic procedural GLB generator on the Hermes side.

Generate a compliant GLB and PLAN3 ZIP package.

Send the package through the existing Hermes Telegram conversation.

Verify that the headset downloads and validates the package.

Deploy and verify the rendered hologram on HoloLens 1.

Record the successful hardware test and its build/commit details.

Integrate one AI 3D generation provider after the pipeline works.

&#x20;Copy milestone checklist

### **Final recommendation**

I would resist the temptation to start with textures, advanced GLB support, Blender generation, persistent anchors or the MCP server.

The most valuable result at this stage is one simple object generated by Hermes, delivered through your existing Telegram conversation and rendered on the actual first-generation HoloLens.

After that, the development risks become much easier to isolate.

**The one architectural decision I would settle now is the Phase 4 control transport:** retain Telegram for all user-facing conversation and model delivery, and evaluate a small authenticated outbound device connection for synchronous scene-control commands. This avoids introducing another Hermes gateway while giving MCP the reliable request/acknowledgement mechanism it needs.

My suggested overall direction is to make HololensHermes a general-purpose holographic client for Hermes, not an IKEA-specific model viewer. HololensIKEA remains a valuable source of proven rendering functionality, and its API-based product models could eventually become another asset source for the same hologram manager.