using System;

namespace QFS
{
    internal sealed class CharacterPhysics
    {
        public CharacterPhysicsMode RequestedMode { get; private set; } = CharacterPhysicsMode.Authored;
        public CharacterPhysicsStatus Status { get; private set; } = CharacterPhysicsStatus.None;
        public ICharacterPhysicsLease Lease { get; private set; }
        public ICharacterPhysicsBackend Backend { get; private set; }
        private ulong _generation;
        private bool _suspended;
        internal System.Collections.Generic.List<CharacterClothDistanceOverride> DistanceOverrides = new System.Collections.Generic.List<CharacterClothDistanceOverride>();

        internal void CaptureDistanceOverrides()
        {
            if (Lease is ICharacterClothLease cloth) cloth.CaptureDistanceOverrides(DistanceOverrides);
        }

        internal void ResetDistanceOverrides()
        {
            if (Lease is ICharacterClothLease cloth) cloth.ResetDistanceOverrides();
            DistanceOverrides.Clear();
        }

        internal void PauseUndrawnCloth() => (Lease as ICharacterClothLease)?.PauseUndrawnCloth();

        public event Action<CharacterPhysicsStatus> StatusChanged;

        public void SetMode(CharacterPhysicsMode mode)
        {
            RequestedMode = mode;
        }

        public bool HasActiveComponents => Lease != null && Lease.IsValid;
        public int ComponentCount => Lease != null ? Lease.ComponentCount : 0;

        public bool TryBeginAttach(CharacterPhysicsRequest request)
        {
            CaptureDistanceOverrides();
            request.PreviousLease = Lease;
            RequestedMode = request.Mode;
            ulong generation = ++_generation;
            Backend = CharacterPhysicsBackendRegistry.Resolve();
            if (Backend == null || !Backend.IsAvailable)
            {
                if (request.PreviousLease != null) Detach();
                SetStatus(request.Mode == CharacterPhysicsMode.All ? CharacterPhysicsStatus.Failed : CharacterPhysicsStatus.Unavailable);
                return false;
            }
            SetStatus(request.PreviousLease != null ? CharacterPhysicsStatus.Rebuilding : CharacterPhysicsStatus.Pending);
            var backend = Backend;
            bool completedSynchronously = false;
            bool submitted = backend.TryAttach(request, (completedLease, status) =>
            {
                completedSynchronously = true;
                if (generation != _generation)
                {
                    if (completedLease != null) backend.Detach(completedLease);
                    return;
                }
                if (status == CharacterPhysicsStatus.Failed && completedLease != null)
                {
                    backend.Detach(completedLease);
                    completedLease = null;
                }
                Lease = completedLease;
                Lease?.SetSuspended(_suspended);
                SetStatus(status);
            }, out ICharacterPhysicsLease lease);
            if (generation == _generation && submitted && lease != null && !completedSynchronously)
            {
                Lease = lease;
                Lease.SetSuspended(_suspended);
            }
            if (generation == _generation && !submitted)
                SetStatus(CharacterPhysicsStatus.Failed);
            return submitted;
        }

        public void NotifyInputsChanged()
        {
            if (Lease != null && Backend != null && Lease.IsValid)
            {
                Backend.NotifyColliderInputsChanged(Lease);
            }
        }

        internal void InvalidatePendingCallbacks()
        {
            if (Status == CharacterPhysicsStatus.Pending || Status == CharacterPhysicsStatus.Rebuilding) _generation++;
        }

        public void SetSuspended(bool suspended)
        {
            _suspended = suspended;
            Lease?.SetSuspended(suspended);
        }

        public void Detach()
        {
            CaptureDistanceOverrides();
            _generation++;
            if (Backend != null && Lease != null)
                Backend.Detach(Lease);
            Lease = null;
            SetStatus(CharacterPhysicsStatus.None);
        }

        public void Reset()
        {
            Detach();
            Backend = null;
        }

        private void SetStatus(CharacterPhysicsStatus status)
        {
            if (Status == status)
                return;
            Status = status;
            StatusChanged?.Invoke(status);
        }
    }
}
