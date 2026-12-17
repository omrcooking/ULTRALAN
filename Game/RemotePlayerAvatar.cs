using ULTRALAN.Net;
using UnityEngine;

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

        private Vector3 _targetPos;
        private float _targetRotY;
        private float _targetPitchX;
        private bool _isSliding;
        private bool _isDashing;

        private Transform _bodyRoot;
        private Transform _head;
        private Transform _armPivot;
        private TextMesh _nameTag;
        private Renderer[] _armorRenderers;
        private Color _baseColor;

        private static readonly Color[] Palette =
        {
            new Color(0.15f, 0.45f, 0.95f), // V1 Blue
            new Color(0.90f, 0.16f, 0.16f), // V2 Red
            new Color(0.95f, 0.75f, 0.15f), // Gabriel Gold
            new Color(0.20f, 0.85f, 0.35f), // Green
            new Color(0.75f, 0.25f, 0.90f), // Purple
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

            // Torso
            var torso = CreatePart("Torso", PrimitiveType.Cube, new Vector3(0f, 1.05f, 0f), new Vector3(0.55f, 0.75f, 0.32f), _baseColor);
            // Legs
            var legs = CreatePart("Legs", PrimitiveType.Capsule, new Vector3(0f, 0.45f, 0f), new Vector3(0.42f, 0.45f, 0.32f), new Color(0.18f, 0.18f, 0.22f));

            // Head + glowing visor
            _head = new GameObject("HeadPivot").transform;
            _head.SetParent(_bodyRoot, false);
            _head.localPosition = new Vector3(0f, 1.62f, 0f);
            CreatePart("Head", PrimitiveType.Cube, Vector3.zero, new Vector3(0.34f, 0.32f, 0.36f), _baseColor, _head);
            CreatePart("Visor", PrimitiveType.Cube, new Vector3(0f, 0.02f, 0.17f), new Vector3(0.24f, 0.12f, 0.06f), new Color(1f, 0.90f, 0.20f), _head, emissive: true);

            // Iconic V1/V2 back wings
            var wingColor = new Color(1f, 0.82f, 0.15f);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 3; i++)
                {
                    var wing = CreatePart($"Wing_{side}_{i}", PrimitiveType.Cube,
                        new Vector3(side * (0.28f + i * 0.12f), 1.25f - i * 0.12f, -0.24f),
                        new Vector3(0.45f, 0.07f, 0.04f), wingColor, _bodyRoot, emissive: true);
                    wing.transform.localRotation = Quaternion.Euler(0f, side * -20f, side * (25f - i * 18f));
                }
            }

            // Weapon arm
            _armPivot = new GameObject("ArmPivot").transform;
            _armPivot.SetParent(_bodyRoot, false);
            _armPivot.localPosition = new Vector3(0.36f, 1.25f, 0.05f);
            CreatePart("Arm", PrimitiveType.Cube, new Vector3(0f, 0f, 0.22f), new Vector3(0.14f, 0.14f, 0.48f), new Color(0.25f, 0.25f, 0.30f), _armPivot);
            CreatePart("Gun", PrimitiveType.Cube, new Vector3(0f, 0.02f, 0.52f), new Vector3(0.10f, 0.16f, 0.30f), new Color(0.12f, 0.12f, 0.15f), _armPivot);

            // Floating Name + HP tag
            var tagObj = new GameObject("NameTag");
            tagObj.transform.SetParent(transform, false);
            tagObj.transform.localPosition = new Vector3(0f, 2.25f, 0f);
            _nameTag = tagObj.AddComponent<TextMesh>();
            _nameTag.text = $"{name} [100]";
            _nameTag.characterSize = 0.08f;
            _nameTag.fontSize = 48;
            _nameTag.anchor = TextAnchor.MiddleCenter;
            _nameTag.alignment = TextAlignment.Center;
            _nameTag.color = Color.white;

            _armorRenderers = torso.GetComponentsInChildren<Renderer>();
            _ = legs;
        }

        private GameObject CreatePart(string partName, PrimitiveType type, Vector3 localPos, Vector3 localScale, Color color, Transform parent = null, bool emissive = false)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = partName;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(parent ?? _bodyRoot, false);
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
            _targetRotY = state.RotY;
            _targetPitchX = state.PitchX;
            Hp = state.Hp;
            _isSliding = (state.Flags & 1) != 0;
            _isDashing = (state.Flags & 2) != 0;
            IsDead = (state.Flags & 4) != 0;

            if (_nameTag != null)
            {
                _nameTag.text = IsDead ? $"{PlayerName} [DEAD]" : $"{PlayerName} [{Hp}]";
                _nameTag.color = IsDead ? Color.red : Color.white;
            }
        }

        private void Update()
        {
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
                _bodyRoot.gameObject.SetActive(!IsDead);
                // Crouch/slide visual tilt
                Vector3 targetScale = _isSliding ? new Vector3(1f, 0.55f, 1f) : Vector3.one;
                _bodyRoot.localScale = Vector3.Lerp(_bodyRoot.localScale, targetScale, Time.deltaTime * 16f);
            }

            if (_armorRenderers != null)
            {
                Color c = _isDashing ? Color.cyan : _baseColor;
                foreach (var r in _armorRenderers)
                {
                    if (r != null && r.material != null)
                        r.material.color = c;
                }
            }

            // Billboard name tag toward local camera
            if (_nameTag != null && Camera.main != null)
            {
                _nameTag.transform.rotation = Quaternion.LookRotation(_nameTag.transform.position - Camera.main.transform.position);
            }
        }
    }
}