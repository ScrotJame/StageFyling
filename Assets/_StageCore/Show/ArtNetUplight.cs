// Optional Art-Net DMX sample (Phase 4): one ArtDMX universe to localhost:6454.
//   ch 1..N : floor uplights along the stage X axis; intensity follows the performer's X
//             (gaussian falloff) and height Y (higher = brighter, the flyer is lit from below)
//   ch N+1  : ceiling wash, off while the performer is tracked (lights would show the cables)
// Off by default; toggled from the Live Control panel. Preallocated packet, connected UDP socket.
using System;
using System.Net.Sockets;
using UnityEngine;

namespace StageFlying.Show
{
    public sealed class ArtNetUplight : MonoBehaviour
    {
        [SerializeField] bool send = false;
        [SerializeField] string host = "127.0.0.1";
        [SerializeField] int port = 6454;
        [SerializeField, Range(0, 15)] int universe = 0;
        [SerializeField, Range(1f, 44f)] float rate = 30f;

        [Header("Fixtures (world X of each floor uplight)")]
        [SerializeField] float[] uplightX = { -6f, -2f, 2f, 6f };
        [SerializeField] float spread = 3f;
        [SerializeField] Vector2 heightRange = new Vector2(0.5f, 7f);
        [SerializeField, Range(0f, 1f)] float uplightFloor = 0.05f;
        [SerializeField, Range(0f, 1f)] float ceilingIdle = 0.8f;

        const int Header = 18, Channels = 512;
        readonly byte[] _packet = new byte[Header + Channels];
        UdpClient _udp;
        float _timer;
        byte _sequence;

        public bool Sending { get => send; set { send = value; if (!send) Close(); } }
        public int PacketsSent { get; private set; }
        /// <summary>Last DMX values (0-255), first channel = uplight 0.</summary>
        public byte GetChannel(int index) => _packet[Header + Mathf.Clamp(index, 0, Channels - 1)];

        void Awake()
        {
            // ArtDMX header (Art-Net 4): "Art-Net\0", OpCode 0x5000 LE, ProtVer 14 BE, Seq, Phys,
            // SubUni + Net (universe LE), Length BE.
            byte[] id = { (byte)'A', (byte)'r', (byte)'t', (byte)'-', (byte)'N', (byte)'e', (byte)'t', 0 };
            Buffer.BlockCopy(id, 0, _packet, 0, 8);
            _packet[8] = 0x00; _packet[9] = 0x50;
            _packet[10] = 0; _packet[11] = 14;
            _packet[13] = 0;
            _packet[14] = (byte)(universe & 0xFF); _packet[15] = (byte)((universe >> 8) & 0x7F);
            _packet[16] = Channels >> 8; _packet[17] = Channels & 0xFF;
        }

        void OnDisable() => Close();

        void Close()
        {
            _udp?.Close();
            _udp = null;
        }

        void Update()
        {
            if (!send) return;
            _timer += Time.unscaledDeltaTime;
            float period = 1f / rate;
            if (_timer < period) return;
            _timer = Mathf.Min(_timer - period, period); // keep the remainder (steady rate), no burst after a hitch

            Compute();
            try
            {
                if (_udp == null) { _udp = new UdpClient(); _udp.Connect(host, port); }
                _packet[12] = _sequence = (byte)(_sequence == 255 ? 1 : _sequence + 1);
                _udp.Send(_packet, _packet.Length);
                PacketsSent++;
            }
            catch (SocketException e)
            {
                Debug.LogWarning($"[StageFlying] Art-Net send failed: {e.Message}");
                Close();
                send = false;
            }
        }

        void Compute()
        {
            bool valid = PerformerState.Valid;
            Vector3 p = PerformerState.Position;
            float h = Mathf.InverseLerp(heightRange.x, heightRange.y, p.y);
            for (int i = 0; i < uplightX.Length && i < Channels - 1; i++)
            {
                float d = (p.x - uplightX[i]) / Mathf.Max(0.1f, spread);
                float v = valid ? uplightFloor + (1f - uplightFloor) * Mathf.Exp(-d * d) * Mathf.Lerp(0.3f, 1f, h) : 0f;
                _packet[Header + i] = (byte)Mathf.RoundToInt(Mathf.Clamp01(v) * 255f);
            }
            _packet[Header + uplightX.Length] = (byte)(PerformerState.Tracked ? 0 : Mathf.RoundToInt(ceilingIdle * 255f));
        }
    }
}
