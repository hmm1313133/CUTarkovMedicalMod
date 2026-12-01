using System;
using CUTarkovMedicalMod.Tests;

var root = RepoLayout.FindRoot();
Console.WriteLine("CUTarkovMedicalMod local regression tests");
Console.WriteLine("repo: " + root);
Console.WriteLine();

var index = new SourceIndex(root);
var runner = new TestRunner();

PureLogicTests.Register(runner);
EffectFrameworkTests.Register(runner);
SourceRules.Register(runner, index);
RewriteRules.Register(runner, index);

return runner.RunAll();
