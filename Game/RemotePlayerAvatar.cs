using System;
using System.Collections.Generic;
using ULTRALAN.Net;
using UnityEngine;
using UnityEngine.AI;

namespace ULTRALAN.Game
{
    public class RemotePlayerHitbox : MonoBehaviour
    {
        public byte PlayerId;
    }

    public class RemotePlayerAvatar : MonoBehaviour
    {
        public byte PlayerId { get; private set; }
        public string PlayerName { get; private set; }
        public int Hp { get; private set; } = 100;
        public bool IsDead { get; private set; }
        public bool HasReceivedState { get; private set; }
        public bool HasRealModel { get; private set; }
        public bool IsSameScene { get; set; } = true;

        private Vector3 _targetPos;
        private Vector3 _velocity;
        private float _targetRotY;
        private float _targetPitchX;
        private bool _isSliding;
        private bool _isDashing;
        private bool _isGrounded = true;

        private Transform _bodyRoot;
        private Transform _head;
        private Transform _armPivot;
        private GameObject _fallbackRoot;
        private GameObject _realModelRoot;
        private Animator _animator;
        private readonly HashSet<string> _animBoolParams = new HashSet<string>();
        private TextMesh _nameTag;
        private readonly List<(Renderer renderer, Color originalColor)> _tintTargets = new List<(Renderer, Color)>();
        private Color _baseColor;
        private float _modelRetryTimer;

        private static readonly Color[] Palette =
        {
            new Color(0.20f, 0.55f, 1.00f), // V1 Blue
            new Color(0.95f, 0.22f, 0.22f), // V2 Red
            new Color(0.95f, 0.78f, 0.18f), // Gabriel Gold
            new Color(0.25f, 0.88f, 0.40f), // Green
            new Color(0.78f, 0.30f, 0.95f), // Purple
        };

        public static RemotePlayerAvatar Create(byte playerId, string name)
        {
            var root = new GameObject($"ULTRALAN_Player_{playerId}_{name}");
            DontDestroyOnLoad(root);
            var avatar = root.AddComponent<RemotePlayerAvatar>();
            avatar.Init(playerId, name);
            return avatar;
        }

        private void Init(byte playerId, string name)
        {
            PlayerId = playerId;
            PlayerName = name;
            _baseColor = Palette[(playerId - 1) % Palette.Length];

            _bodyRoot = new GameObject("BodyRoot").transform;
            _bodyRoot.SetParent(transform, false);

            // Hitbox collider on root for PvP raycasts
            var col = gameObject.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, 0.9f, 0f);
            col.height = 1.8f;
            col.radius = 0.42f;
            col.isTrigger = true;

            var hb = gameObject.AddComponent<RemotePlayerHitbox>();
            hb.PlayerId = playerId;

            // Floating Name + HP tag
            var tagObj = new GameObject("NameTag");
            tagObj.transform.SetParent(transform, false);
            tagObj.transform.localPosition = new Vector3(0f, 2.35f, 0f);
            _nameTag = tagObj.AddComponent<TextMesh>();
            _nameTag.text = $"{name} [100]";
            _nameTag.characterSize = 0.08f;
            _nameTag.fontSize = 48;
            _nameTag.anchor = TextAnchor.MiddleCenter;
            _nameTag.alignment = TextAlignment.Center;
            _nameTag.color = Color.white;

            if (!TryAttachRealModel())
            {
                BuildFallbackModel();
            }
        }

        public bool TryAttachRealModel()
        {
            if (HasRealModel) return true;

            try
            {
                var drm = DefaultReferenceManager.Instance;
                if (drm == null) return false;

                GameObject prefab = drm.v2 != null ? drm.v2 : drm.v2second;
                if (prefab == null) return false;

                // Instantiate inside an inactive holder so enemy Awake()/OnEnable()/Start() never fire
                var holder = new GameObject("ULTRALAN_TempModelHolder");
                holder.SetActive(false);

                var clone = Instantiate(prefab, holder.transform, false);
                clone.name = $"RealV2Model_{PlayerId}";

                // Capture primary SkinnedMeshRenderer before stripping V2 component
                SkinnedMeshRenderer primarySmr = null;
                var v2Comp = clone.GetComponentInChildren<V2>(true);
                if (v2Comp != null)
                {
                    primarySmr = v2Comp.smr;
                }

                // Strip all MonoBehaviours (enemy AI, boss bar, EnemyIdentifier, simplifiers, etc.)
                for (int pass = 0; pass < 4; pass++)
                {
                    var mbs = clone.GetComponentsInChildren<MonoBehaviour>(true);
                    if (mbs.Length == 0) break;
                    foreach (var mb in mbs)
                    {
                        if (mb != null) DestroyImmediate(mb);
                    }
                }

                foreach (var nma in clone.GetComponentsInChildren<NavMeshAgent>(true))
                    if (nma != null) DestroyImmediate(nma);
                foreach (var rb in clone.GetComponentsInChildren<Rigidbody>(true))
                    if (rb != null) DestroyImmediate(rb);
                foreach (var c in clone.GetComponentsInChildren<Collider>(true))
                    if (c != null) DestroyImmediate(c);
                foreach (var aud in clone.GetComponentsInChildren<AudioSource>(true))
                    if (aud != null) DestroyImmediate(aud);

                // Move cleaned model under _bodyRoot
                clone.transform.SetParent(_bodyRoot, false);
                clone.transform.localPosition = Vector3.zero;
                clone.transform.localRotation = Quaternion.identity;
                clone.transform.localScale = Vector3.one;
                SetLayerRecursively(clone, 0);

                Destroy(holder);

                // Remove primitive fallback if it existed
                if (_fallbackRoot != null)
                {
                    Destroy(_fallbackRoot);
                    _fallbackRoot = null;
                    _head = null;
                    _armPivot = null;
                }

                _realModelRoot = clone;
                _realModelRoot.SetActive(true);

                // Setup Animator
                _animator = _realModelRoot.GetComponentInChildren<Animator>(true);
                _animBoolParams.Clear();
                if (_animator != null)
                {
                    _animator.enabled = true;
                    _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    _animator.speed = 1f;
                    foreach (var p in _animator.parameters)
                    {
                        if (p.type == AnimatorControllerParameterType.Bool)
                            _animBoolParams.Add(p.name);
                    }
                }

                // Setup material color tinting so Host (P1) looks V1-Blue and P2 looks V2-Red
                _tintTargets.Clear();
                if (primarySmr != null)
                {
                    RegisterTintRenderer(primarySmr);
                }
                else
                {
                    foreach (var smr in _realModelRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        RegisterTintRenderer(smr);
                }

                HasRealModel = true;

                // Adjust NameTag above V2's head and resize PvP hitbox to match real V2 model
                if (_nameTag != null)
                {
                    float topY = 3.6f;
                    foreach (var r in _realModelRoot.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r != null && r.bounds.size.y > 0.2f)
                            topY = Mathf.Max(topY, (r.bounds.max.y - transform.position.y) + 0.45f);
                    }
                    _nameTag.transform.localPosition = new Vector3(0f, Mathf.Clamp(topY, 3.2f, 4.5f), 0f);
                }

                var cap = GetComponent<CapsuleCollider>();
                if (cap != null)
                {
                    cap.center = new Vector3(0f, 1.5f, 0f);
                    cap.height = 3.0f;
                    cap.radius = 0.65f;
                }

                Plugin.Log?.LogInfo($"Attached real 3D V2 model for player #{PlayerId} ({PlayerName}).");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"Failed to attach real 3D model for player #{PlayerId}: {ex.Message}");
                return false;
            }
        }

        private void RegisterTintRenderer(Renderer r)
        {
            if (r == null) return;
            var mat = r.material; // instances material for this player
            if (mat != null && mat.HasProperty("_Color"))
            {
                Color tinted = PlayerId == 2
                    ? mat.color // Keep classic V2 red for player 2
                    : Color.Lerp(mat.color, _baseColor, 0.72f);
                mat.color = tinted;
                _tintTargets.Add((r, tinted));
            }
        }

        private static void SetLayerRecursively(GameObject obj, int layer)
        {
            obj.layer = layer;
            foreach (Transform child in obj.transform)
                SetLayerRecursively(child.gameObject, layer);
        }

        private void BuildFallbackModel()
        {
            if (_fallbackRoot != null) return;
            _fallbackRoot = new GameObject("FallbackModel");
            _fallbackRoot.transform.SetParent(_bodyRoot, false);

            var torso = CreatePart("Torso", PrimitiveType.Cube, new Vector3(0f, 1.05f, 0f), new Vector3(0.55f, 0.75f, 0.32f), _baseColor, _fallbackRoot.transform);
            CreatePart("Legs", PrimitiveType.Capsule, new Vector3(0f, 0.45f, 0f), new Vector3(0.42f, 0.45f, 0.32f), new Color(0.18f, 0.18f, 0.22f), _fallbackRoot.transform);

            _head = new GameObject("HeadPivot").transform;
            _head.SetParent(_fallbackRoot.transform, false);
            _head.localPosition = new Vector3(0f, 1.62f, 0f);
            CreatePart("Head", PrimitiveType.Cube, Vector3.zero, new Vector3(0.34f, 0.32f, 0.36f), _baseColor, _head);
            CreatePart("Visor", PrimitiveType.Cube, new Vector3(0f, 0.02f, 0.17f), new Vector3(0.24f, 0.12f, 0.06f), new Color(1f, 0.90f, 0.20f), _head, emissive: true);

            var wingColor = new Color(1f, 0.82f, 0.15f);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 3; i++)
                {
                    var wing = CreatePart($"Wing_{side}_{i}", PrimitiveType.Cube,
                        new Vector3(side * (0.28f + i * 0.12f), 1.25f - i * 0.12f, -0.24f),
                        new Vector3(0.45f, 0.07f, 0.04f), wingColor, _fallbackRoot.transform, emissive: true);
                    wing.transform.localRotation = Quaternion.Euler(0f, side * -20f, side * (25f - i * 18f));
                }
            }

            _armPivot = new GameObject("ArmPivot").transform;
            _armPivot.SetParent(_fallbackRoot.transform, false);
            _armPivot.localPosition = new Vector3(0.36f, 1.25f, 0.05f);
            CreatePart("Arm", PrimitiveType.Cube, new Vector3(0f, 0f, 0.22f), new Vector3(0.14f, 0.14f, 0.48f), new Color(0.25f, 0.25f, 0.30f), _armPivot);
            CreatePart("Gun", PrimitiveType.Cube, new Vector3(0f, 0.02f, 0.52f), new Vector3(0.10f, 0.16f, 0.30f), new Color(0.12f, 0.12f, 0.15f), _armPivot);

            _tintTargets.Clear();
            foreach (var r in torso.GetComponentsInChildren<Renderer>())
            {
                if (r != null && r.material != null)
                    _tintTargets.Add((r, _baseColor));
            }
        }

        private GameObject CreatePart(string partName, PrimitiveType type, Vector3 localPos, Vector3 localScale, Color color, Transform parent, bool emissive = false)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = partName;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;

            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                var shader = Shader.Find("Standard") ?? Shader.Find("Unlit/Color");
                var mat = new Material(shader);
                mat.color = color;
                if (emissive && mat.HasProperty("_EmissionColor"))
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", color * 1.5f);
                }
                mr.material = mat;
            }
            return go;
        }

        public void ApplyState(in PlayerStateData state)
        {
            _targetPos = new Vector3(state.PosX, state.PosY, state.PosZ);
            _velocity = new Vector3(state.VelX, state.VelY, state.VelZ);
            _targetRotY = state.RotY;
            _targetPitchX = state.PitchX;
            Hp = state.Hp;
            _isSliding = (state.Flags & 1) != 0;
            _isDashing = (state.Flags & 2) != 0;
            IsDead = (state.Flags & 4) != 0;
            _isGrounded = (state.Flags & 8) != 0;

            if (!HasReceivedState)
            {
                HasReceivedState = true;
                transform.position = _targetPos;
                transform.rotation = Quaternion.Euler(0f, _targetRotY, 0f);
            }

            if (_nameTag != null)
            {
                _nameTag.text = IsDead ? $"{PlayerName} [DEAD]" : $"{PlayerName} [{Hp}]";
                _nameTag.color = IsDead ? Color.red : Color.white;
            }
        }

        private void SetAnimBool(string param, bool value)
        {
            if (_animator != null && _animBoolParams.Contains(param))
                _animator.SetBool(param, value);
        }

        private void Update()
        {
            // Periodically try upgrading from fallback cubes to real 3D V2 model once a level is loaded
            if (!HasRealModel)
            {
                _modelRetryTimer += Time.unscaledDeltaTime;
                if (_modelRetryTimer >= 1.0f)
                {
                    _modelRetryTimer = 0f;
                    TryAttachRealModel();
                }
            }

            // Smooth interpolation
            if (Vector3.Distance(transform.position, _targetPos) > 15f)
                transform.position = _targetPos;
            else
                transform.position = Vector3.Lerp(transform.position, _targetPos, Time.deltaTime * 22f);

            var targetRot = Quaternion.Euler(0f, _targetRotY, 0f);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * 22f);

            if (_head != null)
                _head.localRotation = Quaternion.Euler(_targetPitchX, 0f, 0f);
            if (_armPivot != null)
                _armPivot.localRotation = Quaternion.Euler(_targetPitchX, 0f, 0f);

            if (_bodyRoot != null)
            {
                bool visible = !IsDead && IsSameScene;
                _bodyRoot.gameObject.SetActive(visible);
                if (!HasRealModel)
                {
                    Vector3 targetScale = _isSliding ? new Vector3(1f, 0.55f, 1f) : Vector3.one;
                    _bodyRoot.localScale = Vector3.Lerp(_bodyRoot.localScale, targetScale, Time.deltaTime * 16f);
                }
                else
                {
                    _bodyRoot.localScale = Vector3.one;
                }
            }

            if (_nameTag != null)
            {
                _nameTag.gameObject.SetActive(IsSameScene);
            }

            if (HasRealModel && _animator != null && !IsDead && IsSameScene)
            {
                Vector3 localVel = transform.InverseTransformDirection(_velocity);
                float horizSpeed = new Vector2(localVel.x, localVel.z).magnitude;
                bool moving = horizSpeed > 0.35f && !_isSliding && _isGrounded;
                SetAnimBool("Running", moving);
                SetAnimBool("RunningBack", moving && localVel.z < -0.35f);
                SetAnimBool("RunningLeft", moving && localVel.x < -0.35f);
                SetAnimBool("Sliding", _isSliding);
                SetAnimBool("InAir", !_isGrounded);
                SetAnimBool("Falling", !_isGrounded && _velocity.y < -1.0f);
                SetAnimBool("Aiming", true);
            }

            foreach (var (r, orig) in _tintTargets)
            {
                if (r != null && r.material != null && r.material.HasProperty("_Color"))
                    r.material.color = _isDashing ? Color.cyan : orig;
            }

            // Billboard name tag toward local camera
            if (_nameTag != null && Camera.main != null)
            {
                _nameTag.transform.rotation = Quaternion.LookRotation(_nameTag.transform.position - Camera.main.transform.position);
            }
        }
    }
}
