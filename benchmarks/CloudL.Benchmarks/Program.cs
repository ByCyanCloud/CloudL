using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;

#if DEBUG
Console.Error.WriteLine("请使用 Release 配置运行基准。");
return 1;
#else
// 当前 SqlSugarCore 包带有未优化标记，默认验证器会阻止全部模块启动。
var config = DefaultConfig.Instance.WithOptions(ConfigOptions.DisableOptimizationsValidator);
var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config).ToArray();
return summaries.Length > 0 && summaries.All(s => !s.HasCriticalValidationErrors &&
    s.Reports.Any() && s.Reports.All(r => r.Success)) ? 0 : 1;
#endif
