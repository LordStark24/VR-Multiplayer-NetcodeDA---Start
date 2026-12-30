using System;
using UnityEngine;

namespace QFS
{
    [Serializable]
    internal sealed class RokokoLiveFrame
    {
        public float version;
        public float fps;
        public RokokoScene scene;
    }

    [Serializable]
    internal sealed class RokokoScene
    {
        public float timestamp;
        public RokokoActor[] actors;
    }

    [Serializable]
    internal sealed class RokokoActor
    {
        public string name;
        public RokokoMeta meta;
        public RokokoBody body;
        public RokokoFace face;
    }

    [Serializable]
    internal sealed class RokokoMeta
    {
        public bool hasBody;
        public bool hasFace;
    }

    [Serializable]
    internal sealed class RokokoBody
    {
        public RokokoJoint chest;
        public RokokoJoint head;
    }

    [Serializable]
    internal sealed class RokokoJoint
    {
        public Vector3 position;
        public Quaternion rotation;
    }
}
