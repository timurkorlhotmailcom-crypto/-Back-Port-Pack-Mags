using UnityEngine;

namespace Manimal.LoadAmmoAnim
{
    /// <summary>
    /// Per-family metadata that travels with the bundled animation clips: where the real
    /// magazine / cartridge prefabs sit on the animation bones.
    /// </summary>
    internal sealed class MagAnimFamily
    {
        public string Key = "";
        // Kept for parity with the 3.1.0 data tables. The ppr50 controller has a
        // single set of states, so the suffix is not used for state lookup.
        public string StateSuffix = "";
        // Where the cartridge seats in the magazine the clips were made with,
        // magazine bone space.
        public Vector3 SeatPos;
        public Quaternion SeatRot;
        // How the clip has the round in the hand turned on the frame it seats.
        public Quaternion AnimSeatRot = Quaternion.identity;
        // How far the baked top round travels when it is pushed down a slot.
        public float ShiftTravel;
        // Which way is across the magazine.
        public Vector3 Lateral;

        // the same for every family: the clips are all authored with the prefabs hung on the bones this way
        public static readonly Vector3 MagPos = new Vector3(-0.00016f, 0.08828f, 0.03361f);
        public static readonly Quaternion MagRot = new Quaternion(0.02904f, 0f, 0f, 0.99958f);
        public static readonly Vector3 AmmoPos = new Vector3(0f, 0.0243f, 0f);
        public static readonly Quaternion AmmoRot = new Quaternion(0.70711f, 0f, 0f, 0.70711f);
    }
}
