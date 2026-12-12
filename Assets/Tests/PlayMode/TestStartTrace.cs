using System;
using Game.Tests.PlayMode;
using NUnit.Framework.Interfaces;
using UnityEngine;
using UnityEngine.TestRunner;

[assembly: TestRunCallback(typeof(TestStartTrace))]

namespace Game.Tests.PlayMode
{
    // 全件回帰でハングしたとき、最後に始まったテストをログから特定できるようにする。
    public sealed class TestStartTrace : ITestRunCallback
    {
        private static readonly bool s_IsEnabled = Environment.GetEnvironmentVariable("SISTERGAME_TEST_TRACE") == "1";

        public void RunStarted(ITest testsToRun) { }

        public void RunFinished(ITestResult testResults) { }

        public void TestStarted(ITest test)
        {
            if (s_IsEnabled && !test.IsSuite) { Debug.Log("[TEST-START] " + test.FullName); }
        }

        public void TestFinished(ITestResult result) { }
    }
}
