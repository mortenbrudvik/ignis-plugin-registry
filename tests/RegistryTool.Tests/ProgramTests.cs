using Shouldly;

namespace Ignis.PluginRegistry;

public class ProgramTests
{
    // The runner reads stderr too: a message with a line break could start a line with "::" (a workflow command).
    [Fact]
    public void The_last_resort_message_is_one_line()
    {
        var message = Program.FailureMessage(new InvalidOperationException("bad\n::error::x\r\u0007end"));

        message.ShouldBe("RegistryTool failed: bad ::error::x  end");
    }
}
