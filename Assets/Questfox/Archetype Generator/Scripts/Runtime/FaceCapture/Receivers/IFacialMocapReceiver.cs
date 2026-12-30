using System;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace QFS
{
    internal sealed class IFacialMocapReceiver : FaceCaptureReceiver
    {
        private const int WindowsUdpConnectionReset = -1744830452;
        private const int FastHellos = 5;
        private readonly int _devicePort;
        private readonly byte[] _receive = new byte[2048];
        private readonly byte[] _send = new byte[64];
        private readonly int[] _percents = new int[FaceCaptureShapes.ArKitCount];
        private readonly float[] _values = new float[12];
        private readonly FaceCaptureFrame _frame = new FaceCaptureFrame();
        private Socket _socket;
        private IPEndPoint _device;
        private IPEndPoint _peer;
        private ulong _nonce;
        private ulong _session;
        private uint _schema;
        private uint _lastSequence;
        private bool _hasSequence;
        private uint _ping;
        private int _hellos;
        private int _recoveries;
        private double _nextHello;
        private double _nextPing;
        private double _nextRecovery;
        private double _lastFrame;

        internal IFacialMocapReceiver(FaceCaptureConnection connection, int devicePort) : base(connection)
        {
            _devicePort = devicePort;
        }

        protected override void Run()
        {
            _socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    _socket.IOControl(WindowsUdpConnectionReset, new byte[] { 0 }, null);
                try
                {
                    _socket.Bind(new IPEndPoint(IPAddress.Any, Port));
                }
                catch (SocketException exception)
                {
                    SetState(FaceCaptureReceiverState.Failed, "Cannot listen on UDP port " + Port + ": " + exception.Message);
                    return;
                }
                _device = Resolve();
                _nonce = NewNonce();
                if (_device != null) SetState(FaceCaptureReceiverState.Connecting, "Connecting to " + Address);
                else SetState(FaceCaptureReceiverState.Waiting, "Waiting for the app on UDP port " + Port);
                EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                while (!Stopping)
                {
                    RunTimers(Now);
                    if (!_socket.Poll(50000, SelectMode.SelectRead)) continue;
                    int length;
                    try { length = _socket.ReceiveFrom(_receive, ref remote); }
                    catch (SocketException exception) when (exception.SocketErrorCode == SocketError.MessageSize)
                    {
                        Reject();
                        continue;
                    }
                    StampDatagramReceipt();
                    if (!Fmv3.TryReadHeader(_receive, length, out var header))
                    {
                        Reject();
                        continue;
                    }
                    Handle(header, (IPEndPoint)remote);
                }
                if (_session != 0 && _peer != null) Send(Fmv3.Write(_send, Fmv3.Stop, _session, 0, 0, 0), _peer);
            }
            finally
            {
                _socket.Close();
            }
        }

        private void RunTimers(double now)
        {
            bool awaitingApp = _device != null && State != FaceCaptureReceiverState.Streaming;
            if (awaitingApp && now >= _nextHello)
            {
                bool fastHellosUnanswered = _hellos == FastHellos && State == FaceCaptureReceiverState.Connecting;
                if (fastHellosUnanswered)
                    SetState(FaceCaptureReceiverState.Waiting, "No answer from " + Address + "; open the app and select Face Motion v3, Fixed 52");
                Send(Fmv3.WriteHello(_send, _nonce, RequestedFps, Fmv3.MaxUdp), _device);
                _hellos++;
                _nextHello = now + (_hellos < FastHellos ? 1.0 : 3.0);
            }
            if (State != FaceCaptureReceiverState.Streaming) return;
            if (now >= _nextPing)
            {
                _ping++;
                Send(Fmv3.Write(_send, Fmv3.Ping, _session, 0, _ping, 0), _peer);
                _nextPing = now + 3.0;
            }
            double silent = now - _lastFrame;
            if (silent >= 12.0)
            {
                SetState(FaceCaptureReceiverState.Waiting, "Stream lost; waiting for the app");
            }
            else if (silent >= 3.0 && _recoveries < 3 && now >= _nextRecovery)
            {
                Send(Fmv3.Write(_send, Fmv3.SchemaAck, _session, _schema, 0, 0), _peer);
                Send(Fmv3.Write(_send, Fmv3.GetSchema, _session, 0, 0, 0), _peer);
                _recoveries++;
                _nextRecovery = now + 1.0;
            }
        }

        private void Handle(in Fmv3Header header, IPEndPoint remote)
        {
            switch (header.Type)
            {
                case Fmv3.Schema:
                    OnSchema(header, remote);
                    break;
                case Fmv3.Frame:
                    OnFrame(header, remote);
                    break;
                case Fmv3.Error:
                    SetState(FaceCaptureReceiverState.Waiting, "The app refused (" + Encoding.UTF8.GetString(_receive, Fmv3.HeaderSize, header.Chunk) + "); select Face Motion v3, Fixed 52 in the app");
                    break;
                case Fmv3.Stop:
                    if (header.Session != _session) break;
                    _session = 0;
                    SetState(FaceCaptureReceiverState.Waiting, "The app stopped sending");
                    break;
                case Fmv3.Pong:
                    break;
                default:
                    Reject();
                    break;
            }
        }

        private void OnSchema(in Fmv3Header header, IPEndPoint remote)
        {
            if (!Fmv3.TryReadSchema(_receive, header, out var schema))
            {
                Reject();
                return;
            }
            bool resend = _session != 0 && header.Session == _session;
            bool fresh = schema.Nonce != 0 ? schema.Nonce == _nonce : _device == null || remote.Address.Equals(_device.Address);
            if (!resend && (!fresh || State == FaceCaptureReceiverState.Streaming))
            {
                Reject();
                return;
            }
            if (!schema.Fixed52)
            {
                SetState(FaceCaptureReceiverState.Waiting, "The app sends Face Motion v3 in variable mode; select ARKit 52 (fixed52) in the app");
                return;
            }
            _peer = new IPEndPoint(remote.Address, remote.Port);
            if (!resend)
            {
                _session = header.Session;
                _schema = header.Schema;
                _hasSequence = false;
                _recoveries = 0;
                _lastFrame = Now;
                _nextPing = Now + 3.0;
            }
            Send(Fmv3.Write(_send, Fmv3.SchemaAck, _session, _schema, 0, 0), _peer);
            SetState(FaceCaptureReceiverState.Streaming, "Streaming from " + _peer);
        }

        private void OnFrame(in Fmv3Header header, IPEndPoint remote)
        {
            if (_session == 0 || header.Session != _session || header.Schema != _schema || !remote.Equals(_peer)
                || !Fmv3.TryReadFrame(_receive, header, _percents, _values))
            {
                Reject();
                return;
            }
            if (_hasSequence && !Fmv3.IsNewer(header.Sequence, _lastSequence))
            {
                Reject();
                return;
            }
            _hasSequence = true;
            _lastSequence = header.Sequence;
            _lastFrame = Now;
            _recoveries = 0;
            if (State != FaceCaptureReceiverState.Streaming) SetState(FaceCaptureReceiverState.Streaming, "Streaming from " + _peer);
            Received();
            if (!header.Tracking) return;
            _frame.Clear();
            for (int shape = 0; shape < FaceCaptureShapes.ArKitCount; shape++)
                _frame.Set(shape, Mathf.Max(0f, _percents[shape] * 0.01f), raw: true);
            _frame.SetHeadRotation(Quaternion.Euler(_values[0], _values[1], _values[2]), raw: true);
            _frame.SetHeadPosition(new Vector3(_values[3], _values[4], _values[5]), raw: true);
            _frame.SetEyeAngles(EyeAngles(9), EyeAngles(6), raw: true);
            Deliver(_frame, null, first: true);
        }

        private Vector2 EyeAngles(int offset) => new Vector2(_values[offset + 1], -_values[offset]);

        private void Send(int length, IPEndPoint target) => _socket.SendTo(_send, 0, length, SocketFlags.None, target);

        private IPEndPoint Resolve()
        {
            if (Address.Length == 0) return null;
            if (IPAddress.TryParse(Address, out var address)) return new IPEndPoint(address, _devicePort);
            foreach (var candidate in Dns.GetHostAddresses(Address))
                if (candidate.AddressFamily == AddressFamily.InterNetwork) return new IPEndPoint(candidate, _devicePort);
            throw new SocketException((int)SocketError.HostNotFound);
        }

        private static ulong NewNonce()
        {
            var bytes = new byte[8];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            ulong nonce = BitConverter.ToUInt64(bytes, 0);
            return nonce == 0 ? 1 : nonce;
        }
    }
}
