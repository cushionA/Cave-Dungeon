using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game.Runtime;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    public class ExpeditionAsyncTests
    {
        [TestCase(typeof(AddressableInitializer))]
        [TestCase(typeof(ExpeditionTitle3D))]
        [TestCase(typeof(ExpeditionLoadoutPanel3D))]
        [TestCase(typeof(ExpeditionWorldMap3D))]
        public void AddressableViews_AsyncWork_HasObservableCompletion(Type owner)
        {
            const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Instance
                | BindingFlags.NonPublic | BindingFlags.Public;
            foreach (MethodInfo method in owner.GetMethods(flags))
            {
                if (!method.IsDefined(typeof(AsyncStateMachineAttribute), false)) { continue; }
                Assert.That(method.ReturnType, Is.Not.EqualTo(typeof(void)), owner.Name + "." + method.Name);
            }
        }
    }
}
