# 3D Cloth Simulation in Unity (PBD + Jobs/Burst)

![Made with Unity](https://img.shields.io/badge/Made%20with-Unity-57b9d3.svg?style=for-the-badge&logo=unity) ![Jobs & Burst](https://img.shields.io/badge/Optimized%20with-Jobs%20%26%20Burst-orange.svg?style=for-the-badge)

This project features a high-performance 3D cloth simulation I developed from scratch in Unity. It uses **Position Based Dynamics (PBD)** for stable constraint solving and is heavily optimized using Unity's **C# Job System** and **Burst Compiler**. A key feature is the ability to control the cloth's resolution (`resolutionX`, `resolutionY`) to easily manage the trade-off between visual detail, simulation fidelity, and performance.

---

## 🚀 Key Features

* **Variable Resolution:** I designed the system to generate the cloth grid based on `resolutionX` and `resolutionY` parameters, allowing for easy control over the number of vertices and the simulation's level of detail. Lower resolutions demonstrate hinge-like behavior, while higher resolutions produce a more realistic fabric effect.
* **Robust Structure:** The cloth grid is built using **structural** (horizontal/vertical) and **shear** (diagonal) distance constraints (`Sticks`). Optional **bending** constraints (connecting vertices two steps apart) can be enabled for increased stiffness.
* **Position Based Dynamics (PBD) Solver:** I implemented a PBD solver loop controlled by the `stiffness` parameter (number of iterations). This method ensures constraints are met robustly, preventing unrealistic stretching while allowing adjustable flexibility (low `stiffness` = floppy, high `stiffness` = rigid).
* **High Performance with Jobs & Burst:** The core physics logic (Verlet integration, Stick solving, Collision solving) is parallelized using Unity's C# Job System and significantly accelerated with the Burst Compiler, enabling efficient simulation even at higher resolutions.
* **Interactive Dragging:** You can click and drag any unlocked point on the cloth using the mouse, with the interaction integrated directly into the PBD solver for stability.
* **Basic Collision & Friction:** Includes simple plane collision (floor) with friction.
* **Dynamic Mesh:** The visual mesh and collider are updated in real-time based on the simulated point positions, with normals and tangents recalculated for proper lighting.
* **Debug Visualization:** Includes `OnDrawGizmos` to visualize the underlying stick constraints in the Scene view for debugging.

## 🛠️ How It Works

1.  **Initialization (`Start`)**:
    * A grid of `Point` objects is created based on `resolutionX` and `resolutionY`.
    * `Stick` constraints (structural, shear, optional bending) are generated connecting the points.
    * Points in the top row can optionally be marked as `isLocked`.
    * `NativeArray`s (`positions`, `oldPositions`, `lockedStatus`, `stickData`) are created and populated for the Job System.
    * The initial `Mesh` (vertices and triangles) is generated.
2.  **Input Handling (`Update`)**: Detects mouse clicks via the Input System to select a point (`currentlyDraggedPointIndex`) for dragging.
3.  **Physics Simulation (`FixedUpdate` -> `SimulateWithJobs`)**:
    * **Verlet Step (Job):** Applies gravity and inertia. Runs once.
    * **Solver Loop (Jobs):** Iterates `stiffness` times:
        * **Stick Solver (Job):** Enforces stick length constraints using the "hard" PBD method (direct position correction).
        * **Collision Solver (Job):** Resolves collisions with the floor and applies friction.
        * **Drag Solver (Job):** Moves the dragged point to the mouse target position.
    * Jobs are scheduled with dependencies and completed.
4.  **Visual Update (`FixedUpdate` -> `UpdateMeshVisuals`)**:
    * Physics positions are copied back from `NativeArray`s.
    * Positions are converted to local mesh vertex positions.
    * The `Mesh` vertices, normals, tangents, and bounds are updated.
    * The `MeshCollider` (if used) is updated.

## ⚙️ Setup

1.  Ensure the **Burst** and **Collections** packages are installed.
2.  Create an empty GameObject and attach `ClothSimulation.cs`.
3.  Create a **Two-Sided Material** (e.g., using `URP/Simple Lit` with `Render Face = Both`, or a Legacy Transparent Double-Sided shader) and assign it to the `Mesh Renderer`.
4.  Adjust `Resolution X/Y`, `Size`, `Stiffness`, `Pin Top Row`, etc., in the Inspector.
5.  (Optional) Create a Plane GameObject at the `Floor Level` for visual reference.
6.  Press Play! Observe the cloth simulation and adjust parameters in real-time. Use the Scene view with Gizmos enabled to see the stick constraints.
