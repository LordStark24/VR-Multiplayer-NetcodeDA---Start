using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace QFS
{
    internal sealed class RokokoStudioReceiver : FaceCaptureReceiver
    {
        internal const int DatagramLimit = 65507;
        private const int WindowsUdpConnectionReset = -1744830452;
        private static readonly Quaternion TPoseBasis = new Quaternion(0f, 0f, 1f, 0f);
        private readonly byte[] _receive = new byte[DatagramLimit];
        private readonly float[] _values = new float[FaceCaptureShapes.ArKitCount];
        private readonly FaceCaptureFrame _frame = new FaceCaptureFrame();
        private readonly byte[] _json = new byte[Lz4Frame.MaxDecodedBytes];
        private System.Net.IPAddress _source;
        private double _lastDatagram = double.NegativeInfinity;

        internal RokokoStudioReceiver(FaceCaptureConnection connection) : base(connection)
        {
        }

        protected override void Run()
        {
            var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork,
                System.Net.Sockets.SocketType.Dgram, System.Net.Sockets.ProtocolType.Udp);
            try
            {
                if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
                    socket.IOControl(WindowsUdpConnectionReset, new byte[] { 0 }, null);
                try
                {
                    socket.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Any, Port));
                }
                catch (System.Net.Sockets.SocketException exception)
                {
                    SetState(FaceCaptureReceiverState.Failed, "Cannot listen on UDP port " + Port + ": " + exception.Message);
                    return;
                }
                if (Address.Length > 0 && !System.Net.IPAddress.TryParse(Address, out _source))
                {
                    SetState(FaceCaptureReceiverState.Failed, "Rokoko source address is not an IP: " + Address);
                    return;
                }
                SetState(FaceCaptureReceiverState.Waiting, Silence());
                System.Net.EndPoint remote = new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0);
                while (!Stopping)
                {
                    if (State == FaceCaptureReceiverState.Streaming && Now - _lastDatagram >= 3.0)
                        SetState(FaceCaptureReceiverState.Waiting, Silence());
                    if (!socket.Poll(50000, System.Net.Sockets.SelectMode.SelectRead)) continue;
                    int length;
                    try { length = socket.ReceiveFrom(_receive, ref remote); }
                    catch (System.Net.Sockets.SocketException exception) when (exception.SocketErrorCode == System.Net.Sockets.SocketError.MessageSize)
                    {
                        Reject();
                        continue;
                    }
                    StampDatagramReceipt();
                    if (_source != null && !((System.Net.IPEndPoint)remote).Address.Equals(_source))
                    {
                        Reject();
                        continue;
                    }
                    try
                    {
                        Handle(length);
                    }
                    catch (ArgumentException) { Reject(); }
                    catch (System.IO.InvalidDataException) { Reject(); }
                }
            }
            finally
            {
                socket.Close();
            }
        }

        private string Silence() => "Waiting for Rokoko Studio on UDP port " + Port + " (Unity forwarding or Custom JSON v3)";

        private void Handle(int length)
        {
            bool plainJson = length > 0 && _receive[0] == (byte)'{';
            int size = 0;
            if (!plainJson && (!Lz4Frame.TryDecode(_receive.AsSpan(0, length), _json, out size) || size <= 0))
            {
                Reject();
                return;
            }
            string json = plainJson ? Encoding.UTF8.GetString(_receive, 0, length) : Encoding.UTF8.GetString(_json, 0, size);
            var frame = JsonUtility.FromJson<RokokoLiveFrame>(json);
            if (frame == null || frame.scene == null || frame.scene.actors == null || frame.version < 3f)
            {
                Reject();
                return;
            }
            _lastDatagram = Now;
            Received();
            if (State != FaceCaptureReceiverState.Streaming) SetState(FaceCaptureReceiverState.Streaming, "Streaming from Rokoko Studio");
            bool first = true;
            foreach (var actor in frame.scene.actors)
            {
                if (actor == null || actor.meta == null || !actor.meta.hasFace || actor.face == null) continue;
                Deliver(Build(actor), actor.name, first);
                first = false;
            }
        }

        internal FaceCaptureFrame Build(RokokoActor actor)
        {
            _frame.Clear();
            actor.face.Read(_values);
            for (int shape = 0; shape < FaceCaptureShapes.ArKitCount; shape++)
            {
                float value = _values[shape];
                if (!float.IsFinite(value)) throw new ArgumentException("Invalid Rokoko coefficient " + shape);
                _frame.Set(shape, (value < 0f ? 0f : value) * 0.01f, raw: true);
            }
            if (actor.meta.hasBody && actor.body != null && actor.body.chest != null && actor.body.head != null)
            {
                var chest = Normalize(actor.body.chest.rotation);
                var head = Normalize(actor.body.head.rotation);
                var relative = TPoseBasis * Quaternion.Inverse(chest) * head * Quaternion.Inverse(TPoseBasis);
                _frame.SetHeadRotation(relative, raw: true);
                if (float.IsFinite(actor.body.head.position.x) && float.IsFinite(actor.body.head.position.y) && float.IsFinite(actor.body.head.position.z))
                    _frame.SetHeadPosition(actor.body.head.position, raw: true);
            }
            return _frame;
        }

        private static Quaternion Normalize(Quaternion rotation)
        {
            float length = rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w;
            if (!float.IsFinite(length) || length < 1e-8f) throw new ArgumentException("Rokoko joint rotation is not a finite quaternion");
            float scale = 1f / (float)Math.Sqrt(length);
            return new Quaternion(rotation.x * scale, rotation.y * scale, rotation.z * scale, rotation.w * scale);
        }
    }
}
