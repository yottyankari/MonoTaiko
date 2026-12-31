if (MonoTaiko.Updater.TryApply(args)) return;      // 更新: 新しいほうの exe が、ファイルを入れかえる
using var game = new MonoTaiko.Game1();
game.Run();
