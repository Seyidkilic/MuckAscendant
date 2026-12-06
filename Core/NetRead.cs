using System;
using UnityEngine;

namespace MuckAscendant.Core
{
    /// <summary>A mod message that is too short, out of range or from a different protocol version.</summary>
    public sealed class NetFormatException : Exception
    {
        public NetFormatException(string message) : base(message) { }
    }

    /// <summary>
    /// Checked reads for mod messages. Every value is checked for presence, range and (floats) NaN or infinity. A failed
    /// check throws <see cref="NetFormatException"/>, which <see cref="ModNet"/> turns into a rejected message: nothing of
    /// it is applied and the game's own packet loop keeps running.
    /// </summary>
    public static class NetRead
    {
        /// <summary>Largest coordinate anything in a Muck world can have (the island is about 2.5 km wide).</summary>
        public const float WorldLimit = 5000f;

        public static bool Has(Packet packet, int bytes)
        {
            return packet != null && bytes >= 0 && packet.UnreadLength() >= bytes;
        }

        public static int Int(Packet packet, int min, int max, string what)
        {
            Need(packet, 4, what);
            int value = packet.ReadInt();
            if (value < min || value > max) throw new NetFormatException(what + " " + value + " is outside " + min + ".." + max);
            return value;
        }

        public static float Float(Packet packet, float min, float max, string what)
        {
            Need(packet, 4, what);
            float value = packet.ReadFloat();
            if (float.IsNaN(value) || float.IsInfinity(value) || value < min || value > max)
                throw new NetFormatException(what + " " + value + " is outside " + min + ".." + max);
            return value;
        }

        public static bool Bool(Packet packet, string what)
        {
            Need(packet, 1, what);
            return packet.ReadBool();
        }

        /// <summary>A point in the world.</summary>
        public static Vector3 Position(Packet packet, string what) { return Vector(packet, WorldLimit, what); }

        /// <summary>Any vector whose components are finite and within ±limit.</summary>
        public static Vector3 Vector(Packet packet, float limit, string what)
        {
            Need(packet, 12, what);
            Vector3 value = packet.ReadVector3();
            if (!Finite(value) || Mathf.Abs(value.x) > limit || Mathf.Abs(value.y) > limit || Mathf.Abs(value.z) > limit)
                throw new NetFormatException(what + " " + value + " is not a valid vector");
            return value;
        }

        public static string Text(Packet packet, int maxLength, string what)
        {
            Need(packet, 4, what);
            int length = packet.ReadInt();
            if (length < 0 || length > maxLength || length > packet.UnreadLength())
                throw new NetFormatException(what + " has an invalid length " + length);
            packet.Reset(false);        // steps back over the length, which ReadString reads itself
            return packet.ReadString();
        }

        /// <summary>A value of an enum that is sent as an int. Unknown values (a newer version in the lobby) are rejected.</summary>
        public static T Enum<T>(Packet packet, string what) where T : struct
        {
            Need(packet, 4, what);
            int value = packet.ReadInt();
            if (!System.Enum.IsDefined(typeof(T), value)) throw new NetFormatException(what + " " + value + " is unknown");
            return (T)(object)value;
        }

        public static bool Finite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsNaN(value.y) && !float.IsNaN(value.z)
                && !float.IsInfinity(value.x) && !float.IsInfinity(value.y) && !float.IsInfinity(value.z);
        }

        private static void Need(Packet packet, int bytes, string what)
        {
            if (!Has(packet, bytes)) throw new NetFormatException(what + " is missing (message too short)");
        }
    }
}
