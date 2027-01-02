using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace VRMate.Tests
{
    public class TestModeTests
    {
        private const string On = "{\"type\":\"test_mode\",\"state\":\"on\"}";
        private const string Off = "{\"type\":\"test_mode\",\"state\":\"off\"}";

        [TestCase(On, true)]
        [TestCase(Off, false)]
        public void Parse_RecognizesTestMode(string json, bool expected)
        {
            var message = BrainProtocol.Parse(json);
            Assert.That(message, Is.InstanceOf<TestModeMessage>());
            Assert.That(((TestModeMessage)message).IsOn, Is.EqualTo(expected));
        }

        [TestCase("{\"type\":\"test_mode\",\"state\":\"ON\"}", typeof(IgnoredMessage))]
        [TestCase("{\"type\":\"test_mode\",\"state\":\"off \"}", typeof(IgnoredMessage))]
        [TestCase("{\"type\":\"test_mode\",\"state\":true}", typeof(InvalidMessage))]
        [TestCase("{\"type\":\"test_mode\"}", typeof(InvalidMessage))]
        public void Parse_RejectsUnknownOrMalformedStates(string json, Type expected)
        {
            Assert.That(BrainProtocol.Parse(json), Is.TypeOf(expected));
        }

        [Test]
        public void BrainLink_UpdatesModeAndForgetsItOnDisconnect()
        {
            // EditMode では Start を呼ばず、実際の接続を開かずに受信イベントを渡す。
            var type = Type.GetType("VRMate.BrainLink, Assembly-CSharp", true);
            var dispatch = type.GetMethod("Dispatch", BindingFlags.Instance | BindingFlags.NonPublic);
            var mode = type.GetProperty("IsTestMode");
            Assert.That(mode, Is.Not.Null);
            var host = new GameObject("BrainLink (test)");
            try
            {
                var link = host.AddComponent(type);
                void Receive(LinkEventKind kind, string text = null)
                {
                    dispatch.Invoke(link, new object[] { new LinkEvent(kind, text) });
                }

                Assert.That(mode.GetValue(link), Is.False);
                Receive(LinkEventKind.Message, On);
                Assert.That(mode.GetValue(link), Is.True);
                Receive(LinkEventKind.Message, Off);
                Assert.That(mode.GetValue(link), Is.False);
                Receive(LinkEventKind.Message, On);
                Assert.That(mode.GetValue(link), Is.True);
                Receive(LinkEventKind.Disconnected);
                Assert.That(mode.GetValue(link), Is.False);
                Receive(LinkEventKind.Connected);
                Receive(LinkEventKind.Message, On);
                Assert.That(mode.GetValue(link), Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
