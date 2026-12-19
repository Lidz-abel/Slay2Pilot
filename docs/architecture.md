# From a legal move to an in-game action

A player can ask which card to play, authorize one move or let the assistant continue. All three modes share one ranking. Only the authorization to act changes.

```mermaid
flowchart LR
    L[Windows launcher] -->|verify and start| E[Local CPU engine]
    L -->|install and configure| M[In-game Mod]
    G[Ironclad run] -->|public state and legal moves| M
    M -->|v29 frame on loopback| E
    W[FP32 or INT8] --> E
    E -->|probabilities and frame ID| M
    M --> R[Recommendations and markers]
    R -->|step or autoplay| C{Still legal and current?}
    C -->|yes| G
    C -->|no| M
    M -->|local run summaries| L
```

## The boundary between the game and the model

The [Mod](../mod/src) reads public game state and the legal options in their original order. A card played on two different enemies is two choices. The exported policy takes a 34-field header, a variable set of entity tokens and a variable set of candidates. It excludes the training-only private features. The [decoder](../engine/Frame.cs) checks references, feature values and labels before passing the frame to ONNX Runtime.

A six-layer, four-head Transformer with width 256 encodes the current state. Separate scoring functions handle combat and noncombat candidates. The policy applies softmax over the current legal choices. Its top three appear in the panel, while execution uses the original candidate indices. UI operations such as closing a completed reward screen can have no policy distribution.

The [engine](../engine/Program.cs) listens on a loopback port. A reply includes its request ID, a digest of the observed state, the model identity and the probabilities. The [decision gate](../mod/src/DecisionGate.cs) and [dispatch tracker](../mod/src/DispatchTracker.cs) guard against stale or duplicate execution. When an input cannot be captured, the assistant waits. When a screen changes, an earlier recommendation cannot authorize a different choice. Native screen adapters translate indices to controls. They do not choose a combat strategy.

## Installation and recovery

The [launcher](../app/host) detects the Steam library and checks the build and three assemblies. It verifies the model and catalog hashes, starts the bundled .NET engine and checks its health. Installation stages the Mod outside the game's loader directory before moving it into place. Recognized previous versions go to mods-backups.

WebView2 serves the [local interface](../app/frontend). The desktop host performs file access and process management. A ready engine and an active game connection have distinct status indicators. Successful health checks refresh a local handshake every five seconds. The launcher expires stale connections after 20 seconds and tolerates a 45-second Steam restart. Each engine process has its own session identifier and named mutex. The Mod checks the session on a reply and before dispatch, so restarting a service on the same port also revokes any pending permission. Reconnecting leaves automatic play paused.

The Mod writes aggregate results at the end of a run, before game cleanup can reset HP. The launcher displays the most recent 100 summaries. Inference traffic stays on 127.0.0.1. Missing public model files and upstream catalogs are fetched over HTTPS during setup. No inference server, account, API key or SSH connection is required.

## Training, selection and transfer

The [training configuration](../configs/final.json) comes from the final PPO continuation on v0.114.0. Starting from randomly initialized project weights, training reached 800,007,311 decisions. Selection on the shared 512-seed development panel chose the EMA checkpoint at 740,092,633 decisions. Independent confirmation used separate paired panels. See the [selection curve and outcome breakdown](../evaluation/README.md).

For v0.115.0 the [exporter](../inference/export.py) verifies the source hash and target catalog, loads content features by name and zeros the newly introduced vocabulary rows. Both ONNX graphs keep dynamic entity and action counts. The smaller graph stores 11,534,336 lookup weights in groups of 32 signed bytes with a group scale. The remaining computation uses FP32. No additional training is performed during conversion.

The public release contains the inference graphs, evaluation evidence and client source. Original optimizer state, private replay frames, raw training logs, game assets and the PyTorch training checkpoint are excluded. Building a Mod from source requires the matching game and pinned upstream encoder. Re-exporting from PyTorch requires the original frozen checkpoint. The released graphs are sufficient for inference and validation.
