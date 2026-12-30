using System;
using UnityEngine;

namespace QFS.Demo
{
    [Serializable]
    internal struct DemoSpeaker
    {
        public ArchetypeGeneratorRecipe Character;
        public AudioClip Voice;
        [TextArea(2, 4)] public string Script;
        [Tooltip("Word timings of the voice. Characters are counted in the script without its [tags].")] public VoiceMark[] Marks;
    }
}
