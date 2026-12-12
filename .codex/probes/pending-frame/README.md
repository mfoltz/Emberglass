# Pending-frame diagnostic

In a disposable checkout, run `git apply .codex/probes/pending-frame/enable.patch` and copy `.codex/probes/pending-frame/PendingFrameSnapshot.cs` to `API/Client/PendingFrameSnapshot.cs` before building the diagnostic DLL. The patch adds the original assignment, owner-mismatch, and frame snapshots for the Windows observer. Production retries a pending assignment after the main-thread queue drains.
