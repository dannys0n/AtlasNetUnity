using System.Collections.Generic;
using UnityEngine;

namespace AtlasNet
{
    public sealed partial class NetworkRigidbody
    {
        // Each prop has one lease. Keep the set small and rooted at an
        // authoritative body, even when the next contact is a borrowed ghost.
        private const int MaxBorrowed = 3;
        private const double RenewAfter = .08, ContactGrace = .12;
        // Include a round trip, a renewal interval and tick scheduling.
        // Only the driver compares the echoed request time with its clock.
        private const double DriverTimeout = .55, OwnerTimeout = .7;
        private enum Role { Free, Pending, Borrowed, Lent }
        private Role role;
        private List<NetworkRigidbody> loans;
        private NetworkRigidbody partner, contact;
        private uint partnerEpoch;
        private static ulong nextLease;
        private ulong lease, lastFrame;
        private double deadline, lastContact, requestedAt, retryAfter;
        private Vector3 lentVelocity, lentSpin;
        private Vector3 localContact, peerContact;
        private float contactTolerance;
        private static double Now => Time.realtimeSinceStartupAsDouble;
        internal bool Borrowed => role == Role.Borrowed;
        private bool Eligible => isActiveAndEnabled && IsSpawned && ServerPushBody &&
            autoUpdateKinematicState && NetworkManager.DelegatePhysicsContacts &&
            NetworkManager.ShardGhostHaloRadius > 0 && NetworkObject.ParentEntityId.Value == 0;

        private static bool CanDrive(NetworkRigidbody driver, NetworkRigidbody cargo) =>
            driver.Eligible && cargo.Eligible && driver.NetworkManager == cargo.NetworkManager &&
            driver.NetworkObject.SimulationWorker != cargo.NetworkObject.SimulationWorker &&
            cargo.OwnerSession.Value == 0 && (driver.OwnerSession.Value != 0 ||
                driver.NetworkObject.EntityId.Value < cargo.NetworkObject.EntityId.Value);

        private bool TryDelegate(Collision hit)
        {
            if (!Eligible || !hit.rigidbody || hit.contactCount == 0 ||
                !hit.rigidbody.TryGetComponent<NetworkRigidbody>(out var other) ||
                !other.IsSpawned || !other.NetworkObject.IsGhost) return false;
            var driver = Borrowed ? partner : this;
            if (!driver || !driver.HasAuthority || driver.role != Role.Free ||
                !CanDrive(driver, other) || Now < other.retryAfter) return false;
            if (other.role == Role.Free)
            {
                driver.loans ??= new List<NetworkRigidbody>(MaxBorrowed);
                if (driver.loans.Count >= MaxBorrowed) return false;
                driver.loans.Add(other);
                other.Link(Role.Pending, driver, ++nextLease);
                other.requestedAt = double.NegativeInfinity;
                other.deadline = Now + DriverTimeout;
                other.contact = this;
            }
            if (other.partner != driver) return false;
            // Preserve a direct link in preference to a chain through another ghost.
            if (other.contact != this && this != driver) return true;
            other.contact = this;
            var point = hit.GetContact(0);
            other.localContact = Quaternion.Inverse(other.body.rotation) * (point.point - other.body.position);
            other.peerContact = Quaternion.Inverse(body.rotation) * (point.point - body.position);
            other.contactTolerance = point.thisCollider.contactOffset + point.otherCollider.contactOffset;
            other.lastContact = Now;
            return true;
        }

        private void Link(Role next, NetworkRigidbody peer, ulong token)
        {
            role = next;
            partner = peer;
            partnerEpoch = peer.NetworkObject.AuthorityEpoch;
            lease = token;
            lastFrame = 0;
        }

        private bool ValidPartner => partner && partner.Eligible && Eligible &&
            partner.NetworkObject.AuthorityEpoch == partnerEpoch &&
            (role == Role.Lent ? HasAuthority && partner.NetworkObject.IsGhost :
                partner.HasAuthority && NetworkObject.IsGhost);

        private void EndLease()
        {
            if (loans != null)
                while (loans.Count > 0) loans[loans.Count - 1].EndLease();
            if (role == Role.Lent && body)
            {
                body.isKinematic = false;
                body.linearVelocity = lentVelocity;
                body.angularVelocity = lentSpin;
            }
            if (Borrowed && body) body.isKinematic = true;
            if (role == Role.Pending || Borrowed) partner.loans.Remove(this);
            role = Role.Free;
            partner = contact = null;
        }

        private void CheckLease()
        {
            if (role == Role.Free || (ValidPartner && Now < deadline)) return;
            if (role == Role.Pending) retryAfter = Now + OwnerTimeout;
            EndLease();
        }

        private bool StillTouching()
        {
            if (!contact || (contact != partner && (!contact.Borrowed || contact.partner != partner))) return false;
            if (Now - lastContact <= ContactGrace) return true;
            var b = contact.body;
            if (body.IsSleeping() && b.IsSleeping()) return false;
            Vector3 a = body.position + body.rotation * localContact;
            Vector3 c = b.position + b.rotation * peerContact;
            float margin = contactTolerance + Physics.defaultContactOffset;
            return (a - c).sqrMagnitude <= margin * margin;
        }

        private void TickLease()
        {
            CheckLease();
            if (role != Role.Pending && !Borrowed) return;
            bool release = !StillTouching();
            var source = partner.NetworkObject;
            if (Borrowed)
                SendAuthorityFrom(source, nameof(PhysicsPoseRpc), source.EntityId.Value, partnerEpoch,
                    NetworkObject.AuthorityEpoch, lease, ++lastFrame, body.position, body.rotation,
                    body.linearVelocity, body.angularVelocity, release);
            if (release) { EndLease(); return; }
            if (Now - requestedAt < RenewAfter) return;
            requestedAt = Now;
            SendAuthorityFrom(source, nameof(PhysicsRequestRpc), source.EntityId.Value, partnerEpoch,
                NetworkObject.AuthorityEpoch, lease, requestedAt, contact.NetworkObject.EntityId.Value);
        }

        [Rpc(SendTo.Authority, InvokePermission = RpcInvokePermission.Server)]
        private void PhysicsRequestRpc(ulong id, uint epoch, uint targetEpoch, ulong token, double sent, ulong anchor)
        {
            if (!HasAuthority || NetworkObject.AuthorityEpoch != targetEpoch || loans?.Count > 0 ||
                !NetworkManager.TryGet(new EntityId(id), out var source) || !source.IsGhost ||
                source.AuthorityEpoch != epoch || !source.TryGetComponent<NetworkRigidbody>(out var driver) ||
                !CanDrive(driver, this)) return;
            if (role == Role.Free)
            {
                var adjacent = driver;
                if (anchor != id && (!NetworkManager.TryGet(new EntityId(anchor), out var parent) ||
                    !parent.TryGetComponent(out adjacent) || adjacent.role != Role.Lent ||
                    adjacent.partner != driver || adjacent.partnerEpoch != epoch)) return;
                if (Vector3.Distance(body.position, adjacent.body.position) >
                    ContactRadius + adjacent.ContactRadius + .5f) return;
                Link(Role.Lent, driver, token);
                lentVelocity = body.linearVelocity;
                lentSpin = body.angularVelocity;
                body.isKinematic = true;
                receivedPushes.Clear();
            }
            if (role != Role.Lent || partner != driver || partnerEpoch != epoch || lease != token) return;
            deadline = Now + OwnerTimeout;
            driver.SendAuthorityFrom(NetworkObject, nameof(PhysicsGrantRpc),
                NetworkObject.EntityId.Value, targetEpoch, epoch, token, sent,
                body.position, body.rotation, lentVelocity, lentSpin);
        }

        [Rpc(SendTo.Authority, InvokePermission = RpcInvokePermission.Server)]
        private void PhysicsGrantRpc(ulong id, uint epoch, uint targetEpoch, ulong token, double sent,
            Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 spin)
        {
            if (NetworkObject.AuthorityEpoch != targetEpoch || Now >= sent + DriverTimeout ||
                !NetworkManager.TryGet(new EntityId(id), out var obj) || obj.AuthorityEpoch != epoch ||
                !obj.TryGetComponent<NetworkRigidbody>(out var cargo) || cargo.partner != this ||
                !cargo.ValidPartner || cargo.lease != token || Now >= cargo.deadline) return;
            if (cargo.role == Role.Pending)
            {
                cargo.role = Role.Borrowed;
                var b = cargo.body;
                b.isKinematic = false;
                b.position = position;
                b.rotation = rotation;
                b.linearVelocity = velocity;
                b.angularVelocity = spin;
            }
            cargo.deadline = System.Math.Max(cargo.deadline, sent + DriverTimeout);
        }

        [Rpc(SendTo.Authority, InvokePermission = RpcInvokePermission.Server)]
        private void PhysicsPoseRpc(ulong id, uint epoch, uint targetEpoch, ulong token, ulong frame,
            Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 spin, bool release)
        {
            if (role != Role.Lent || Now >= deadline || !ValidPartner || lease != token || partnerEpoch != epoch ||
                NetworkObject.AuthorityEpoch != targetEpoch || partner.NetworkObject.EntityId.Value != id ||
                frame <= lastFrame || !Finite(position) || !Finite(new Vector3(rotation.x, rotation.y, rotation.z)) ||
                !float.IsFinite(rotation.w) || !Finite(velocity) || !Finite(spin)) return;
            lastFrame = frame;
            body.position = position;
            body.rotation = rotation;
            lentVelocity = velocity;
            lentSpin = spin;
            if (release) EndLease();
        }
    }
}
