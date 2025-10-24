using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Jobs;
using Unity.Burst;
using Unity.Collections;
using Unity.Mathematics;
using System; // Para Tuple

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class ClothSimulation : MonoBehaviour
{
    [Header("Generación de Tela")]
    [Min(2)] public int resolutionX = 15;
    [Min(2)] public int resolutionY = 15;
    public Vector2 size = new Vector2(5f, 5f);
    public bool addBendingSticks = true;
    public bool pinTopRow = true;

    [Header("Simulación")]
    public float3 gravity = new float3(0f, -9.81f, 0f);
    [Tooltip("Iteraciones del Solver. Bajo = Flexible, Alto = Rígido.")]
    [Range(1, 30)]
    public int stiffness = 10; // Controla la flexibilidad
    [Range(0.8f, 1.0f)]
    public float damping = 0.99f;

    [Header("Interacción")]
    [Range(0f, 1f)]
    public float floorFriction = 0.95f;
    public float floorLevel = -3f;

    // --- ¡VOLVEMOS A AÑADIR ESTO! ---
    [Header("Obstáculos")]
    public List<SphereCollider> sphereObstacles;
    // ---------------------------------

    // --- Listas y Arrays ---
    private List<Point> allPoints = new List<Point>();
    private List<Stick> sticks = new List<Stick>();
    private Mesh mesh;
    private Vector3[] verticesManaged;
    private int[] trianglesManaged;

    // NativeArrays para Jobs
    private NativeArray<float3> positions;
    private NativeArray<float3> oldPositions;
    private NativeArray<bool> lockedStatus;
    private NativeArray<StickData> stickData;
    private NativeArray<float3> verticesNative;
    private NativeArray<SphereObstacleData> sphereObstacleData; // ¡Y ESTO!

    // Interacción
    private int currentlyDraggedPointIndex = -1;
    private float3 mouseTargetPosition;
    private Collider meshOrBoxCollider;

    // Estructuras para Jobs
    private struct StickData { public int indexA; public int indexB; public float length; }
    private struct SphereObstacleData { public float3 center; public float radiusSquared; } // ¡Y ESTO!

    // Clases Point y Stick
    public class Point { public float3 position; public float3 oldPosition; public bool isLocked = false; public Point(float3 pos) { position = pos; oldPosition = pos; } }
    public class Stick { public Point pointA; public Point pointB; public float length; public Stick(Point pA, Point pB) { pointA = pA; pointB = pB; length = math.distance(pA.position, pB.position); } }


    void Start()
    {
        mesh = new Mesh();
        GetComponent<MeshFilter>().mesh = mesh;

        CreateClothGrid();
        InitializePhysicsArrays(); // Inicializa sphereObstacleData
        InitializeMesh();

        allPoints.Clear();
        sticks.Clear();
    }

    void OnDestroy()
    {
        if (positions.IsCreated) positions.Dispose();
        if (oldPositions.IsCreated) oldPositions.Dispose();
        if (lockedStatus.IsCreated) lockedStatus.Dispose();
        if (stickData.IsCreated) stickData.Dispose();
        if (verticesNative.IsCreated) verticesNative.Dispose();
        if (sphereObstacleData.IsCreated) sphereObstacleData.Dispose(); // ¡Limpiar!
    }

    void CreateClothGrid()
    {
        // (Sin cambios)
        allPoints.Clear(); sticks.Clear();
        float spacingX = size.x / (resolutionX - 1); float spacingY = size.y / (resolutionY - 1);
        for (int y = 0; y < resolutionY; y++) { for (int x = 0; x < resolutionX; x++) { float posX = (x * spacingX) - (size.x / 2f); float posZ = (y * spacingY) - (size.y / 2f); allPoints.Add(new Point(transform.TransformPoint(new float3(posX, 0, posZ)))); } }
        for (int y = 0; y < resolutionY; y++) { for (int x = 0; x < resolutionX; x++) { int current = x + y * resolutionX; if (x < resolutionX - 1) { int right = (x + 1) + y * resolutionX; sticks.Add(new Stick(allPoints[current], allPoints[right])); } if (y < resolutionY - 1) { int up = x + (y + 1) * resolutionX; sticks.Add(new Stick(allPoints[current], allPoints[up])); } if (x < resolutionX - 1 && y < resolutionY - 1) { int upRight = (x + 1) + (y + 1) * resolutionX; sticks.Add(new Stick(allPoints[current], allPoints[upRight])); } if (x > 0 && y < resolutionY - 1) { int upLeft = (x - 1) + (y + 1) * resolutionX; sticks.Add(new Stick(allPoints[current], allPoints[upLeft])); } } }
        if (addBendingSticks) { for (int y = 0; y < resolutionY; y++) { for (int x = 0; x < resolutionX; x++) { int current = x + y * resolutionX; if (x < resolutionX - 2) { sticks.Add(new Stick(allPoints[current], allPoints[current + 2])); } if (y < resolutionY - 2) { sticks.Add(new Stick(allPoints[current], allPoints[current + 2 * resolutionX])); } } } }
        if (pinTopRow) { for (int x = 0; x < resolutionX; x++) { int pointIndex = x + (resolutionY - 1) * resolutionX; if (pointIndex >= 0 && pointIndex < allPoints.Count) { allPoints[pointIndex].isLocked = true; } } }
    }

    void InitializePhysicsArrays()
    {
        // Arrays para puntos y sticks (Sin cambios)
        positions = new NativeArray<float3>(allPoints.Count, Allocator.Persistent); oldPositions = new NativeArray<float3>(allPoints.Count, Allocator.Persistent); lockedStatus = new NativeArray<bool>(allPoints.Count, Allocator.Persistent);
        for (int i = 0; i < allPoints.Count; i++) { positions[i] = allPoints[i].position; oldPositions[i] = allPoints[i].oldPosition; lockedStatus[i] = allPoints[i].isLocked; }
        stickData = new NativeArray<StickData>(sticks.Count, Allocator.Persistent);
        for (int i = 0; i < sticks.Count; i++) { int indexA = allPoints.IndexOf(sticks[i].pointA); int indexB = allPoints.IndexOf(sticks[i].pointB); if (indexA != -1 && indexB != -1) { stickData[i] = new StickData { indexA = indexA, indexB = indexB, length = sticks[i].length }; } }

        // Array para datos de esferas (Restaurado)
        if (sphereObstacles != null && sphereObstacles.Count > 0)
        {
            sphereObstacleData = new NativeArray<SphereObstacleData>(sphereObstacles.Count, Allocator.Persistent);
            UpdateSphereObstacleData();
        }
        else
        {
            sphereObstacleData = new NativeArray<SphereObstacleData>(0, Allocator.Persistent);
        }
    }

    // Función para actualizar esferas (Restaurada)
    void UpdateSphereObstacleData()
    {
        if (sphereObstacles == null || !sphereObstacleData.IsCreated || sphereObstacleData.Length != sphereObstacles.Count)
        {
            if (sphereObstacleData.IsCreated) sphereObstacleData.Dispose();
            int count = (sphereObstacles != null) ? sphereObstacles.Count : 0;
            sphereObstacleData = new NativeArray<SphereObstacleData>(count, Allocator.Persistent);
            if (count == 0) return;
        }
        for (int i = 0; i < sphereObstacles.Count; i++)
        {
            SphereCollider sphere = sphereObstacles[i];
            if (sphere == null || !sphere.enabled || !sphere.gameObject.activeInHierarchy)
            {
                sphereObstacleData[i] = new SphereObstacleData { center = float3.zero, radiusSquared = -1f }; continue;
            }
            float sphereRadius = sphere.radius * sphere.transform.lossyScale.x;
            sphereObstacleData[i] = new SphereObstacleData { center = sphere.transform.TransformPoint(sphere.center), radiusSquared = sphereRadius * sphereRadius };
        }
    }

    void InitializeMesh()
    {
        // (Sin cambios)
        verticesManaged = new Vector3[allPoints.Count]; verticesNative = new NativeArray<float3>(allPoints.Count, Allocator.Persistent);
        List<int> tris = new List<int>(); for (int y = 0; y < resolutionY - 1; y++) { for (int x = 0; x < resolutionX - 1; x++) { int bl = x + y * resolutionX; int br = (x + 1) + y * resolutionX; int tl = x + (y + 1) * resolutionX; int tr = (x + 1) + (y + 1) * resolutionX; tris.Add(bl); tris.Add(tl); tris.Add(br); tris.Add(br); tris.Add(tl); tris.Add(tr); } }
        trianglesManaged = tris.ToArray();
        mesh.Clear(); mesh.vertices = verticesManaged; mesh.triangles = trianglesManaged; mesh.RecalculateNormals(); mesh.RecalculateBounds(); mesh.RecalculateTangents();
        meshOrBoxCollider = GetComponent<Collider>(); if (meshOrBoxCollider == null) { if (resolutionX * resolutionY > 4) { meshOrBoxCollider = gameObject.AddComponent<MeshCollider>(); } else { meshOrBoxCollider = gameObject.AddComponent<BoxCollider>(); } }
        if (meshOrBoxCollider is MeshCollider mc) { mc.sharedMesh = mesh; }
    }

    void Update()
    {
        // Input (Sin cambios)
        if (Mouse.current == null) return; if (Mouse.current.leftButton.wasPressedThisFrame) { Ray ray = Camera.main.ScreenPointToRay(Mouse.current.position.ReadValue()); if (meshOrBoxCollider != null && meshOrBoxCollider.Raycast(ray, out RaycastHit hit, 100f)) { currentlyDraggedPointIndex = FindClosestPointIndex(hit.point); } }
        if (Mouse.current.leftButton.wasReleasedThisFrame) { currentlyDraggedPointIndex = -1; }

        // Actualizar datos de esferas (Restaurado)
        UpdateSphereObstacleData();
    }

    void FixedUpdate()
    {
        // Arrastre (Sin cambios)
        if (currentlyDraggedPointIndex != -1) { if (Mouse.current == null) return; if (currentlyDraggedPointIndex >= 0 && currentlyDraggedPointIndex < positions.Length) { Plane plane = new Plane(Camera.main.transform.forward, positions[currentlyDraggedPointIndex]); Ray ray = Camera.main.ScreenPointToRay(Mouse.current.position.ReadValue()); if (plane.Raycast(ray, out float distance)) { mouseTargetPosition = ray.GetPoint(distance); } } else { currentlyDraggedPointIndex = -1; } }

        SimulateWithJobs();
        UpdateMeshVisuals();
    }

    private void SimulateWithJobs()
    {
        // (Sin cambios en cómo se agendan los jobs)
        float dt = Time.fixedDeltaTime;
        var verletJob = new VerletJob { positions = this.positions, oldPositions = this.oldPositions, locked = this.lockedStatus, gravity = this.gravity, damping = this.damping, dtSqr = dt * dt };
        JobHandle verletHandle = verletJob.Schedule(positions.Length, 64);
        JobHandle solverHandle = verletHandle;
        for (int i = 0; i < stiffness; i++)
        {
            var stickJob = new StickSolverJob { positions = this.positions, locked = this.lockedStatus, stickData = this.stickData };
            JobHandle stickHandle = stickJob.Schedule(stickData.Length, 64, solverHandle);

            // Pasamos sphereObstacleData al CollisionJob (Restaurado)
            var collisionJob = new CollisionJob { positions = this.positions, oldPositions = this.oldPositions, locked = this.lockedStatus, floorFriction = this.floorFriction, floorY = this.floorLevel, sphereObstacles = this.sphereObstacleData };
            JobHandle collisionHandle = collisionJob.Schedule(positions.Length, 64, stickHandle);

            if (currentlyDraggedPointIndex != -1) { var dragJob = new DragJob { positions = this.positions, oldPositions = this.oldPositions, draggedIndex = this.currentlyDraggedPointIndex, mouseTargetPos = this.mouseTargetPosition }; solverHandle = dragJob.Schedule(collisionHandle); } else { solverHandle = collisionHandle; }
        }
        solverHandle.Complete();
    }

    private void UpdateMeshVisuals()
    {
        // (Sin cambios)
        if (!positions.IsCreated || !verticesNative.IsCreated || verticesManaged == null || mesh == null) return;
        positions.CopyTo(verticesNative);
        for (int i = 0; i < positions.Length; i++) { verticesManaged[i] = transform.InverseTransformPoint((Vector3)verticesNative[i]); }
        mesh.vertices = verticesManaged; mesh.RecalculateNormals(); mesh.RecalculateBounds(); mesh.RecalculateTangents();
        if (meshOrBoxCollider is MeshCollider mc) { mc.sharedMesh = null; mc.sharedMesh = mesh; }
    }

    private int FindClosestPointIndex(Vector3 worldPosition)
    {
        // (Sin cambios)
        int closestIndex = -1; float minDistanceSqr = Mathf.Infinity; float3 posFloat3 = (float3)worldPosition;
        for (int i = 0; i < positions.Length; i++) { if (lockedStatus[i]) continue; float distSqr = math.lengthsq(posFloat3 - positions[i]); if (distSqr < minDistanceSqr) { minDistanceSqr = distSqr; closestIndex = i; } }
        if (minDistanceSqr > 1f * 1f) { return -1; }
        return closestIndex;
    }

    // --- JOBS ---

    // VerletJob (Sin cambios)
    [BurstCompile] struct VerletJob : IJobParallelFor { public NativeArray<float3> positions; public NativeArray<float3> oldPositions; [ReadOnly] public NativeArray<bool> locked; public float3 gravity; public float damping; public float dtSqr; public void Execute(int index) { if (locked[index]) return; float3 velocity = (positions[index] - oldPositions[index]) * damping; oldPositions[index] = positions[index]; positions[index] += velocity + gravity * dtSqr; } }

    // --- StickSolverJob ¡CON LÓGICA "DURA"! ---
    [BurstCompile]
    struct StickSolverJob : IJobParallelFor
    {
        [NativeDisableParallelForRestriction] public NativeArray<float3> positions;
        [ReadOnly] public NativeArray<bool> locked;
        [ReadOnly] public NativeArray<StickData> stickData;

        public void Execute(int index)
        {
            StickData stick = stickData[index];
            if (locked[stick.indexA] && locked[stick.indexB]) return;

            float3 posA = positions[stick.indexA];
            float3 posB = positions[stick.indexB];

            float3 delta = posB - posA;
            float currentLength = math.length(delta);
            if (currentLength < 0.0001f) return;

            // Calculamos la dirección y el punto medio
            float3 stickDir = delta / currentLength; // Normalizado
            float3 stickCenter = (posA + posB) / 2f;
            float halfLength = stick.length / 2f;

            // Forzamos las posiciones directamente
            if (!locked[stick.indexA])
                positions[stick.indexA] = stickCenter - stickDir * halfLength;
            if (!locked[stick.indexB])
                positions[stick.indexB] = stickCenter + stickDir * halfLength;
        }
    }
    // ------------------------------------

    // CollisionJob CON ESFERAS (Restaurado)
    [BurstCompile]
    struct CollisionJob : IJobParallelFor
    {
        public NativeArray<float3> positions;
        public NativeArray<float3> oldPositions;
        [ReadOnly] public NativeArray<bool> locked;
        public float floorFriction;
        public float floorY;
        [ReadOnly] public NativeArray<SphereObstacleData> sphereObstacles;

        public void Execute(int index)
        {
            if (locked[index]) return;
            float3 pos = positions[index]; float3 oldPos = oldPositions[index]; bool collisionOccurred = false;
            // A. Suelo
            if (pos.y < floorY) { pos.y = floorY; oldPos.y = floorY; float velX = pos.x - oldPos.x; float velZ = pos.z - oldPos.z; velX *= floorFriction; velZ *= floorFriction; oldPos.x = pos.x - velX; oldPos.z = pos.z - velZ; collisionOccurred = true; }
            // B. Esferas
            for (int k = 0; k < sphereObstacles.Length; k++) { SphereObstacleData sphere = sphereObstacles[k]; if (sphere.radiusSquared < 0) continue; float3 direction = pos - sphere.center; float distSq = math.lengthsq(direction); if (distSq < sphere.radiusSquared) { float distance = math.sqrt(distSq); if (distance < 0.0001f) { direction = new float3(0, 1, 0); distance = 0.0001f; } float3 normal = direction / distance; float radius = math.sqrt(sphere.radiusSquared); pos = sphere.center + normal * radius; oldPos = pos; collisionOccurred = true; } }
            if (collisionOccurred) { positions[index] = pos; oldPositions[index] = oldPos; }
        }
    }

    // DragJob (Sin cambios)
    [BurstCompile] struct DragJob : IJob { public NativeArray<float3> positions; public NativeArray<float3> oldPositions; public int draggedIndex; public float3 mouseTargetPos; public void Execute() { if (draggedIndex != -1 && draggedIndex < positions.Length) { positions[draggedIndex] = mouseTargetPos; oldPositions[draggedIndex] = mouseTargetPos; } } }
}