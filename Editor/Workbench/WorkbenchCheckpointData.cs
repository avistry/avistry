using System;
using System.Collections.Generic;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed class WorkbenchCheckpointData : ScriptableObject
    {
        [Serializable]
        internal struct SceneLink
        {
            public string owner;
            public int component;
            public string property;
            public string target;
        }

        public string avatarId;
        public string title;
        public GameObject prefab;
        public List<SceneLink> sceneLinks = new List<SceneLink>();
    }
}
