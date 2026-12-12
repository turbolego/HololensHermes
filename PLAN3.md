# **Making Hermes generate and place 3D holograms on HoloLens 1**

Technically feasible with your existing architecture

My recommendation is to build on the existing **HololensHermes + HololensIKEA Direct3D implementation**, with Hermes responsible for generating models and HoloLens responsible for downloading, rendering and positioning them.

You already have most of the difficult HoloLens rendering technology in HololensIKEA. The missing link is getting generated models from Hermes into the running application and turning them into independently manageable holograms.

There is no need to migrate to Unity, introduce OpenXR, or build another Telegram gateway.

## **1. What you already have**

I examined both repositories, including the model parser, renderer, Telegram controller, spatial mapping services and project documentation.

[Microsoft HoloLens 1 AR-Brille Development Edition online mieten bei www.vr-brille-mieten.de](https://images.openai.com/static-rsc-4/l9yL6Vw3bzdMC6ZATZGxd1q8CZLlmiAe7d_2kmJqm0ADslWNRacfBO1RrncDw1aQgsGV3Pom089N58EMDSWq_VoXLzNhxQHGDwiAJm6kn3u5tms8w2SbohPEGDpQ_4s2EM00zslLsyJE1BPMEbPOZhqjCCyNqQW5FGe2QgtgOrQ?purpose=inline)

**HololensHermes**

Existing foundation

- Native HoloLens 1 UWP application.
- Custom Direct3D 11 / SharpDX rendering.
- Direct Telegram user client using TDLib.
- Existing text, photo, voice and holographic conversation UI.
- Spatial mapping and persistent spatial-anchor services.

[GitHub repository](https://github.com/turbolego/HololensHermes?utm_source=chatgpt.com) · [Agent interface plan](https://github.com/turbolego/HololensHermes/blob/main/AGENT_INTERFACE_PLAN.md?utm_source=chatgpt.com)

[3D model Ikea Bookshelf Billy Wood 80x28x202cm VR / AR / low-poly | CGTrader](https://images.openai.com/static-rsc-4/uU76WivQidTenEX7l_NI8ur7c-IjmZ82riEy4Nwz3yTkKdWEmXbFKN8-0TZMzwWzrjFXmUAMIdC2nKawosg95F9V33pd8sEkqb7JiGExr6EttNbtSPFES579qCtrIS8duXY0y9TUrKbBejRIq1aaba-eLtuiGhxqASzQNBxSDUQ?purpose=inline)

**HololensIKEA**

Reusable 3D pipeline

- Downloads GLB models at runtime.
- Parses GLB 2.0.
- Decodes Draco-compressed geometry.
- Creates Direct3D vertex and index buffers.
- Supports multiple independently positioned models.
- Has gaze-and-air-tap movement and rotation handles.

[GitHub repository](https://github.com/turbolego/HololensIKEA?utm_source=chatgpt.com) · [Implementation documentation](https://github.com/turbolego/HololensIKEA/blob/main/README.md?utm_source=chatgpt.com)

### **The most important discovery**

HololensIKEA already contains a working implementation pattern for exactly what we need.

Its `Services/ModelService3D.cs` handles:

1. Retrieving a GLB model.
2. Parsing its binary and JSON sections.
3. Extracting positions, normals and triangle indices.
4. Decoding `KHR_draco_mesh_compression`.
5. Normalizing geometry and dimensions.
6. Passing the result to the Direct3D renderer.

`Content/GltfMeshRenderer.cs` then creates GPU buffers and renders the geometry.

The IKEA application also implements multiple product instances, with independent position, rotation and interaction.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://raw.githubusercontent.com\&sz=32)

GitHub+4



**We should extract this reusable functionality rather than develop a second 3D engine.**

### **What is missing in HololensHermes?**

There are four important gaps:

| Capability                    | Current situation                                                                                  |
| ----------------------------- | -------------------------------------------------------------------------------------------------- |
| Receive generated models      | TDLib document handling is missing                                                                 |
| Import GLB                    | No GLB importer in the Hermes application                                                          |
| Render arbitrary models       | Existing Direct3D renderers handle other holographic content                                       |
| Place models on real surfaces | Spatial mapping and anchor scaffolding exist, but the complete placement workflow is not connected |

In particular, `TelegramConversationController.cs` currently processes text and photo messages. Other message types are reduced to a generic `[media]` preview. It already has a reusable TDLib file-download mechanism that can be extended for document attachments.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://raw.githubusercontent.com\&sz=32)

GitHub+3



## **2. Recommended architecture**

The most interesting part is that Hermes does not need to communicate directly with the HoloLens over a new protocol.

Your existing Telegram conversation can transport the generated 3D model.

[Microsoft HoloLens Microsoft Corporation Mixed Reality Virtual Reality Holography PNG](https://images.openai.com/static-rsc-4/qgX-vy5AdiN6U-4b1RFI13WIdbpWb8Sr8uP1WgT8CFzBF11hpvm6JcRnq4rbcqQBGZs_mKXM5OT2HRK9Vsc6PP0o-fT6oBJ5F9Yfe5TdDo60nykQ7c7W6ELBmG29S2tA4xJ7ZK3ztM6JJWqmjDwnSoPt3tX1fqKcBcS6_Vq_fqU?purpose=inline)

**HololensHermes**

User describes a hologram using text, voice or a photo

Existing Telegram conversation / TDLib

**Hermes Agent (your existing deployment)**

**Understands the request**

Determines the object, style, dimensions and placement preference.

**3D generation**

Calls Meshy, Tripo or a procedural model generator.

**Model optimization**

Validates GLB, reduces geometry and creates a manifest.

**Telegram delivery**

Packages the model and delivers it as a native Telegram attachment.

Telegram document attachment

**HololensHermes model manager**

Receive and download model

Verify and parse GLB

Create Direct3D hologram

Place in real-world coordinates

The advantage is that your existing Hermes bot remains the only agent. The headset simply becomes another Telegram client for that agent.

## **3. How Hermes can generate the 3D models**

There are three particularly interesting approaches.

### **Option A: Meshy AI (my recommended starting point)**

[10+ Incredible Meshy Prompts You Should Try - Blog - Meshy](https://images.openai.com/static-rsc-4/7CBlKf6ZhlFIBWZt8U2F0DNJV2n3lrjUnuOoBj7Puyy1ITUbxTf_v3bb4c4JN-sq_sb5VtQEjJ9Iqq51YZb2WngycQLtRab7jXORkOK9EKIMAwA6hXbcm0eUke2nwA6wHVmuE2mZTUh-en6YhfYkFy3q6iZc0LpkUGVZSV1c83o?purpose=inline)

**Meshy**

Existing Hermes integration

Text-to-3D, image-to-3D, remeshing and model downloads

[Meshy website](https://www.meshy.ai/?utm_source=chatgpt.com)

This is particularly interesting because Meshy has already published an integration specifically for AI agents.

The official `meshy-3d-agent` skill supports Hermes Agent.

Installation:

```
npx skills add meshy-dev/meshy-3d-agent
```

It uses the Meshy CLI and supports browser-based authentication. Node.js 22.12 or later is required.

Alternatively, Meshy supplies a dedicated MCP server with tools for:

- Text-to-3D generation.
- Image-to-3D generation.
- Texture generation.
- Remeshing and geometry optimization.
- Model conversion.
- Task status and model downloads.

The MCP server can run locally or remotely.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://docs.meshy.ai\&sz=32)

Meshy Docs+2



**Why I like this option:** you can give Hermes model-generation capabilities without implementing the actual AI generation pipeline yourself.

There are two things to check before committing:

1. Generation consumes Meshy credits.
2. Available model downloads and formats depend on the subscription plan. The documentation distinguishes downloadable files from encrypted previews, so verify GLB export entitlement on the account you intend to use.&#x20;

   [image](https://www.google.com/s2/favicons?domain=https://raw.githubusercontent.com\&sz=32)

   GitHub+1



### **Option B: Tripo AI API**

[Tripo API | Integrate, Automate, and Scale with AI 3D Modeling](https://images.openai.com/static-rsc-4/-Zw5Ma-B6XJW9YhCoh-5oWVlWE8KutqMQ81HqvHEDuOQXLPfCz8omWJ1Yu2ZhqQvd5sBMjBxdYwH2JOoME8qK2A728iXCjT9t5GRO03OUVDQulRidqLh0zpDXJzGuwbssuwkvia7NDmn7M2BaHg25py0Bx-d7Vd68mb9NVZdWVI?purpose=inline)

**Tripo**

Direct text-to-3D and image-to-3D REST API

[Tripo website](https://www.tripo3d.ai/?utm_source=chatgpt.com)

Tripo provides a straightforward asynchronous API:

```
POST /v3/generation/text-to-model
          |
          v
      task_id
          |
          v
GET /v3/tasks/{task_id}
          |
          v
      status=success
          |
          v
   output.model_url
          |
          v
      Download GLB
```

Its documentation describes typical generation times of approximately 10–120 seconds. The resulting model URL expires after five minutes, so it must be downloaded promptly.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://developers.tripo3d.com\&sz=32)

Tripo Developers+1



One detail matters for your importer: Tripo offers geometry compression using Meshopt. Your existing IKEA parser handles uncompressed geometry and Draco, but not Meshopt. Initially, disable Meshopt compression or add its decoder to the importer.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://developers.tripo3d.ai\&sz=32)

Tripo Developers+1



### **Option C: Procedural 3D generation**

[Procedural Furniture Pack](https://images.openai.com/static-rsc-4/ZZueFBDRDrWUD0I1DL38gYxuJ9au_wtlg12VnnTbEzouxIcMqIUeonTcUqfqgdxtAqxS2KX9l3W4F63Sc92NzSjGLARdpTZDBDYVIdRCVoSEXtHUVV9eq-INS5EkSgjOSaHjEeW8I61QHMB9KNIvT2fqhpQnHaUNUw2d_v4HfUg?purpose=inline)

[Architectural design with Blender: Generate complex staggered building forms](https://images.openai.com/static-rsc-4/sUqtnQhvm_LInoGUSV-w8G4M89E0Kw2uxhS4b07oFUK81lgYx3It4HYmjndEeUko9wJKxJ_gwqrKoltCn9jR-YvxaOLauCV45WWiotLV7NMPMH_NipoOA3pvds1CPWqbcidwJHVDanF5JecRjtlIZbAAVzPf3jhIYAakqFfXFcI?purpose=inline)

[Primitive Modeling Challenge: Robot - CG Cookie](https://images.openai.com/static-rsc-4/zx2tw7zKKMWpytADPlP0ibUGb0YatjUn92vxZZ9-5zlRf7FxG4Lq5PwB9Hqj6F0rOVFtb40zrx0txuQX3LZ2-CyLQRZPmlawfsSADl1-44U67kDqVqyF4TuHX0-MmieOihhp7P0vC12u7MLe7n54IvSeYwYB7SROE_GfC69fX2k?purpose=inline)

12

This is an interesting additional possibility, particularly for objects that don't require highly realistic geometry.

Hermes can create structured descriptions of an object and use Blender's Python API to generate its geometry.

For example:

```
{
  "object": "desk",
  "dimensions": {
    "width": 1.2,
    "height": 0.75,
    "depth": 0.65
  },
  "materials": [
    {
      "part": "top",
      "color": "#8B5A2B"
    },
    {
      "part": "legs",
      "color": "#333333"
    }
  ]
}
```

Blender can generate the geometry and export it as GLB.

This approach is useful for furniture, room layouts, geometric objects, diagrams, arrows and technical visualizations. It is much less suitable for realistic animals or organic characters.

**I would implement this as a second generation backend**, rather than making it the only approach.

### **My recommendation**

Start with Meshy or Tripo, but design a provider-independent model-generation interface.

| Requirement                       | Preferred approach   |
| --------------------------------- | -------------------- |
| Realistic objects                 | Meshy or Tripo       |
| Create from a photograph          | Image-to-3D          |
| Furniture and geometric objects   | Procedural Blender   |
| Fast technical holograms          | Procedural geometry  |
| Different providers in the future | Provider abstraction |

The HoloLens should not care which service generated the model.

## **4. Sending the model through Telegram**

There is an important detail I discovered in the current Hermes Telegram implementation.

Hermes supports sending generated files using its `MEDIA:` directive. However, its documented supported extensions include ZIP archives but do not currently include `.glb` or `.gltf`.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://hermes-agent.nousresearch.com\&sz=32)

Hermes Agent+1



There are two solutions.

Recommended for initial implementation

**Package the GLB in a ZIP archive.**

The Hermes agent generates:

```
hologram-001.zip
│
├── model.glb
├── manifest.json
└── preview.png
```

The agent sends:

```
I've created your hologram.

MEDIA:/path/to/hologram-001.zip
```

Hermes delivers it as a native Telegram attachment.

This is already compatible with the documented Hermes attachment mechanism.

Alternatively, extend Hermes' supported media extensions to include `.glb` and `.gltf`. That would allow direct document delivery, but requires a change to its file-delivery implementation.

There is one deployment consideration: when Hermes uses a Docker terminal backend, the final file must be placed in a volume accessible to the gateway host. Otherwise, the gateway cannot attach the generated file to Telegram.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://hermes-agent.nousresearch.com\&sz=32)

Hermes Agent



### **The manifest**

I recommend including a JSON manifest so the headset knows what to do with each model.

For example:

```
{
  "schemaVersion": 1,
  "assetId": "hologram-001",
  "name": "Wooden desk",
  "format": "glb",
  "units": "meters",
  "recommendedScale": 1.0,
  "placement": "surface",
  "surfacePreference": "horizontal",
  "persistent": true,
  "sha256": "<model-hash>"
}
```

The placement preference is important.

Hermes determines that the user wants an object on a desk. The HoloLens, not Hermes, determines the actual spatial position by observing the physical environment.

## **5. Implementing the model receiver in HololensHermes**

This is where I would reuse your existing Telegram implementation.

Your `TelegramConversationController.cs` already receives updates through:

```
var message = update as TdApi.UpdateNewMessage;

if (message != null)
{
    AddMessage(message.Message, true);
}
```

The `AddMessage()` method currently distinguishes text and photos.

Add a third message type:

```
var document =
    message.Content as TdApi.MessageDocument;
```

Then identify supported model packages by filename and MIME type.

The new workflow becomes:

```
Telegram UpdateNewMessage
          |
          v
    MessageDocument
          |
          v
    Validate filename
          |
          v
    DownloadFile (TDLib)
          |
          v
    Save to LocalFolder
          |
          v
    Extract ZIP and manifest
          |
          v
    Verify model and SHA256
          |
          v
    GLB parser
          |
          v
    Model manager
```

There is already a method named `DownloadFileBytesAsync()` that uses TDLib's `DownloadFile`. It can be generalized to accept document file IDs.

For model files, I would save directly into application-local storage rather than always allocating the entire download as a byte array.

Also add safeguards for maximum download size, archive expansion limits, ZIP path traversal and invalid GLB data.

### **Important: GLB compatibility**

The existing IKEA importer is a very good foundation, but it isn't a complete glTF renderer.

I identified two important limitations:

**1. Textures**

`GltfMeshRenderer.cs` calculates vertex colours from surface normals and material colours.

It does not currently render the full embedded PBR texture pipeline.

That means a detailed AI-generated object might appear as a flat grey or simply coloured object, even though the GLB contains textures.

For the first implementation, use untextured models with simple materials. Later, extend the renderer to read UV coordinates, embedded images and base-colour textures.

**2. Index buffer size**

Your renderer uses:

```
Format.R16_UInt
```

The parser also uses 16-bit indices (`ushort`).

Consequently, you need to constrain model geometry to 16-bit-compatible indices, or extend the parser and renderer to support 32-bit indices.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://raw.githubusercontent.com\&sz=32)

GitHub+1



My initial recommendation is to keep generated models relatively low-poly, impose a strict vertex limit below 65,536, and profile performance on the actual headset before increasing the geometry budget.

## **6. Placing the holograms in the physical world**

[Microsoft HoloLens Now Available For Developers And Enterprises](https://images.openai.com/static-rsc-4/FK55SPhb_pQAT6-9pVW5gvg42sB3CL1VRCkKqI-E2LjPcUwQInRNxIT6YCPPT-rZrSmWh2NXhVkcYMZd-7216LkYzPCmYu1hbm5h-FEhwcnz9t2q39bHkNRPlHk1v2B5n88heoGf8DgEjvGXrfzMBVO30UuHcXXj6S-Hc3LgJ_0?purpose=inline)

[PresseBox](https://images.openai.com/static-rsc-4/TYS-BCljGT3NaEsy3KneavyAm5WHjc8EstPwZyZ8qQd4RyoSsjawfSR-z6wG5lb6m2AsfhuQG3-w4KwoT_4C0APmDkTlhd1-yopDy4n1VAvGywrfXLJtbtX9M0x1qGr9VafCYiFhEUVT3oha9yFz6yhXPc-FbAN22VTItoK1lcc?purpose=inline)

[Azure Spatial Anchors Service Helps Create Mixed Reality Experiences](https://images.openai.com/static-rsc-4/N8u16bjHt0ZkDrEN3QdOanQ4QjvinHWGnYtTkX62TqSajzHBRZRUBMSTTYoo3CsZJBNzukEpcn8VKptvIsimv4yx0SIeAVw2o2m0pAFDZAedCGViiBSqbavfjSOMHvLJrmlc4afsxp1850dqVdvs9Mb7t05iP5xpevXa94Hu9nI?purpose=inline)

14

This is the most interesting extension of your existing application.

There are three levels of placement.

### **Level 1: Place in front of the user**

MVP

When a model arrives:

1. Calculate the current HoloLens head position and forward direction.
2. Position the model approximately 1–1.5 metres in front of the user.
3. Center it and adjust its height.
4. Display a placement confirmation.
5. Allow the user to move and rotate it using gaze and air tap.

This is straightforward and does not require surface detection.

It gives you an end-to-end working feature relatively quickly.

### **Level 2: Place on real surfaces**

Main objective

Imagine saying:

> Hermes, create a small wooden table and put it on the desk in front of me.

The application should:

1. Activate spatial mapping.
2. Obtain the scanned environment mesh.
3. Cast a ray from the user's gaze direction.
4. Identify the intersected surface.
5. Determine its surface normal.
6. Orient the model appropriately.
7. Position its bottom against the surface.
8. Ask for confirmation before committing the placement.

Microsoft explicitly supports spatial mapping on HoloLens 1, including using scanned real-world surfaces to position holograms.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://learn.microsoft.com\&sz=32)

Microsoft Learn+1



Your `SpatialMappingService.cs` already creates a `SpatialSurfaceObserver` and defines spatial bounding volumes. The corresponding renderer is also present.

However, the current README says that the mesh visualization and interaction are not yet fully connected. You will need to implement the mesh ingestion and actual ray/surface intersection logic.

### **Level 3: Persistent holograms**

Advanced

You already have:

`Services/AnchorStoreService.cs`

It uses:

```
SpatialAnchor.TryCreateRelativeTo(...)
```

and:

```
SpatialAnchorManager.RequestStoreAsync()
```

to persist spatial anchors.

This can be extended so that each generated hologram has its own saved anchor.

For example:

```
Saved holograms
│
├── hologram-001
│   ├── model.glb
│   ├── manifest.json
│   └── spatial-anchor-id
│
├── hologram-002
│   ├── model.glb
│   ├── manifest.json
│   └── spatial-anchor-id
│
└── hologram-003
    ├── model.glb
    ├── manifest.json
    └── spatial-anchor-id
```

There is one modification needed: the existing anchor service saves anchors with identity rotation. It should be extended to preserve the hologram's full position and rotation, and associate each saved anchor with its model metadata.

That would allow users to close the application and later restore holograms in their original mapped locations. This depends on the headset recognizing the same physical space.

## **7. The interaction I would aim for**

The real value comes from making model generation part of the normal Hermes conversation.

Imagine this interaction:

Create a realistic wooden dining chair. Make it approximately 85 cm tall and place it beside my desk.

[3D Marcus Samuelsson Dining Chair - TurboSquid 2300678](https://images.openai.com/static-rsc-4/X1RJ8GNAOtqP7kCEV5iySt3LtpJ62p_3LlGIX3p6UYmaJYAQbuBDmdOhGYChqVRdVRozQUTL1o6c7do6cRIqs0koNJPZnvyR3C3BSaFwcXTPQBd_NoHv5uScQtrMxjnuO2fRBwRWjwxB3hGFRcG7UfsOJmNv1sh6tWbWPUD9lj8?purpose=inline)

**Hermes**

I'll create a 3D model of a wooden dining chair with a height of 85 cm.

Generating model...

Model ready

[3D Almeco RIERA WOOD DINING CHAIR - TurboSquid 2297008](https://images.openai.com/static-rsc-4/qUEJ22-4fZGvyRk4EL8OCd0PNueMpDwJbfa1s6h9OD2IYGZYICi6kbCsS3uC_uIxUOkcij42NBg5AwDx-iI0G0EmmdYnNJVRb-uvNsTEgByEztf3Wr4n-ma--xXoN_kSMdgzEJfJLtBrxVZ3eL_9XsMpbeJLEvlAmtHzf9f3Qrg?purpose=inline)

[turbosquid.com](https://www.turbosquid.com/3d-models/3d-almeco-riera-wood-dining-chair-2297008?utm_source=chatgpt.com)

Generated GLB model

**HololensHermes**

New hologram received.

Name: Dining chair

Height: 0.85 m

Placement: Searching for nearby horizontal surface.

Placement preview

[Case study - Building HoloSketch, a spatial layout and UX sketching app for HoloLens - Mixed Reality | Microsoft Learn](https://images.openai.com/static-rsc-4/JlyUhyzZEppMKtTqtIhjlPoCLvAAXePRC_SnefTIGOXit2VNNUfkd1nVCp-nuuULaVa2m63WuvK_VqILvNT5lZgqsehAT1G7sdeTa64rP_9U0VKnfY7-gF92pTphHwCuUTdahBAK6VwovVHo_ZxLnEhcOxHNB11Mk2EVW8UGC48?purpose=inline)

[learn.microsoft.com](https://learn.microsoft.com/th-th/windows/mixed-reality/out-of-scope/case-study-building-holosketch%2C-a-spatial-layout-and-ux-sketching-app-for-hololens?utm_source=chatgpt.com)

Move

Rotate

Delete

Confirm

Move it 20 centimetres to the left.

**Hermes**

Done. The chair has been moved and its position saved.

Notice that the user's movement instruction can be translated into a structured scene operation rather than generating another model.

This suggests that the model manager should eventually support operations such as:

| Operation  | Effect                          |
| ---------- | ------------------------------- |
| CREATE     | Receive and display a new model |
| MOVE       | Change position                 |
| ROTATE     | Change orientation              |
| SCALE      | Change dimensions               |
| DELETE     | Remove one hologram             |
| DELETE_ALL | Clear the holographic scene     |
| SAVE       | Persist the spatial anchor      |
| RESTORE    | Restore saved holograms         |

Hermes can invoke these operations through a small dedicated tool interface, while Telegram can still carry the model files.

# **8. Proposed implementation plan**

I would divide the development into five phases.

**Phase 1: Prove AI-generated GLB delivery**

Start here

Reuse HololensIKEA's parser and renderer.

- Integrate Meshy or Tripo with Hermes.
- Generate a simple untextured GLB.
- Package it with a manifest.
- Deliver it to the existing Telegram conversation as a ZIP.
- Build a minimal TDLib document receiver.

**Acceptance:** Ask Hermes to create a cube or chair and receive the model as a Telegram document on HoloLens.

**Phase 2: General-purpose hologram renderer**

- Extract generic GLB functionality from HololensIKEA.
- Create a `HologramModelManager`.
- Support multiple independent models.
- Add model caching and deletion.
- Add basic size, colour and geometry validation.

**Acceptance:** Display several independently movable AI-generated models simultaneously.

**Phase 3: Spatial placement**

- Connect `SpatialMappingService` to actual mesh ingestion.
- Implement gaze-ray surface intersection.
- Align models to horizontal surfaces.
- Reuse manipulation handles from HololensIKEA.
- Add per-model persistent spatial anchors.

**Acceptance:** Put a generated chair on a real desk and restore it after restarting the application.

**Phase 4: Hermes scene-control tools**

Create a small MCP integration for operations such as `create_hologram`, `move_hologram`, `remove_hologram` and `list_holograms`.

The file-generation operation and scene-control operation should remain separate.

**Acceptance:** Give Hermes natural-language commands to create and manipulate existing holograms.

**Phase 5: Advanced generation**

- Image-to-3D using photographs captured by HoloLens.
- Textured models.
- Procedural Blender generation.
- Model previews and progressive refinement.
- Potential model animation.

**Acceptance:** Create more sophisticated holograms using either descriptions or photographs.

### Implementation clarifications from feedback

- Keep the existing Telegram conversation as the user-facing chat and initial
  asset-delivery channel. Do not add another Hermes gateway or a second
  process polling the same Telegram bot.
- Keep asset generation separate from scene instantiation. Hermes generates
  and sends a package with an `assetId`; `create_hologram` creates an instance
  from an asset already received and cached, and returns an `instanceId`.
- The scene-control transport is still an open decision. Evaluate Telegram
  structured control messages against an authenticated outbound device
  connection; the latter is the recommended option for bounded execution
  acknowledgements. Do not report success until the headset acknowledges the
  operation.
- Version scene commands and correlate results by `operationId`. Include
  explicit queued, executing, success, rejected, failed, and timeout states.
- Treat spatial anchors as committed placement, not moving previews: create an
  anchor only after confirmation and replace it when a committed model moves
  to a new permanent location.
- Verify incoming model documents against the selected private bot's Telegram
  sender identity. A valid checksum establishes file integrity, not sender
  authenticity.
- Define asset-local and HoloLens-world coordinate frames and unit conversion
  before exposing model transformations. Existing size/geometry limits are
  not a substitute for measuring GPU memory and frame time on HoloLens 1.

## **9. Important HoloLens 1 limitations**

One architectural decision is especially important: keep the native Direct3D approach.

Microsoft's current documentation specifies that:

- HoloLens 1 does not support OpenXR.
- Unity 2020 and later cannot target HoloLens 1.
- Unity 2019 LTS with Legacy Built-in XR is the compatible Unity route.
- December 2024 was the final monthly servicing update for HoloLens 1.&#x20;

  [image](https://www.google.com/s2/favicons?domain=https://learn.microsoft.com\&sz=32)

  Microsoft Learn+1



This makes your existing native UWP approach sensible.

AI generation should happen on Hermes' host or in a cloud service. The HoloLens should only download, decode and render the final model.

Also, distinguish between *near-real-time* and continuous generation. Current AI generators run asynchronously, often taking tens of seconds. A procedural model-generation backend can offer a much faster experience for simpler objects. The application can nevertheless provide immediate feedback through progress messages and preview models.

## **10. My recommended technical stack**

| Component            | Technology                               |
| -------------------- | ---------------------------------------- |
| Agent                | Your existing Hermes Agent               |
| Agent integration    | Hermes MCP + custom HoloLens tools       |
| Initial 3D generator | Meshy skill or Tripo API                 |
| Procedural generator | Blender Python                           |
| Model format         | GLB 2.0                                  |
| Model transport      | Telegram document (initially ZIP)        |
| Telegram receiver    | Existing TDLib client                    |
| GLB parser           | Extracted HololensIKEA implementation    |
| Compression          | Draco or uncompressed geometry initially |
| Rendering            | Direct3D 11 / SharpDX                    |
| Placement            | HoloLens Spatial Mapping                 |
| Persistence          | SpatialAnchorStore                       |
| Local model storage  | UWP ApplicationData.LocalFolder          |

## **11. The first development task I would assign**

I would deliberately avoid implementing the complete AI generation and spatial placement system in one go.

Start with a very small vertical slice:

**Have Hermes prepare a deterministic, untextured cube, deliver it as a ZIP attachment through Telegram, and render it as a hologram on HoloLens 1.**

This proves the most important interfaces:

1. Hermes can prepare a compatible asset.
2. The existing Telegram conversation can transport it.
3. TDLib can receive and download it.
4. The HololensHermes application can parse the file.
5. Direct3D can render a dynamically generated hologram.

Use a small deterministic procedural generator first, not an AI provider.
After the end-to-end device test passes, integrate one AI generation provider.
This keeps generator compatibility separate from Telegram, TDLib, package
validation, and rendering failures.

**My strongest recommendation:** make HololensIKEA's GLB parsing, Draco decoding and Direct3D rendering a reusable component shared by both repositories. HololensIKEA then becomes a source of real-world product models, while Hermes can generate practically any type of 3D object.

The result would be much more interesting than simply displaying AI-generated models: Hermes would become an agent capable of creating and manipulating persistent holographic objects in the user's physical environment.