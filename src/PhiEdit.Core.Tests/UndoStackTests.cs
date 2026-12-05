using PhiEdit.Core.Editing;
using Xunit;

namespace PhiEdit.Core.Tests;

public class UndoStackTests
{
    [Fact]
    public void Push_WhenRedoThrows_RollsBackAndPreservesHistory()
    {
        var stack = new UndoStack();
        var value = 0;
        Assert.Throws<InvalidOperationException>(() => stack.Push(new DelegateAction("失败", () =>
        {
            value = 1;
            throw new InvalidOperationException("redo");
        }, () => value = 0)));

        Assert.Equal(0, value);
        Assert.False(stack.CanUndo);
        Assert.False(stack.CanRedo);
    }

    [Fact]
    public void NegativeLimit_IsClampedAndDoesNotLoop()
    {
        var stack = new UndoStack { Limit = -1 };
        stack.Push(new DelegateAction("no history", () => { }, () => { }));
        Assert.False(stack.CanUndo);
    }

    [Fact]
    public void Redo_WhenActionThrows_RemainsRedoable()
    {
        var stack = new UndoStack();
        var value = 0;
        var fail = false;
        stack.Push(new DelegateAction("toggle", () =>
        {
            if (fail)
            {
                throw new InvalidOperationException("redo");
            }

            value = 1;
        }, () => value = 0));
        stack.Undo();
        fail = true;

        Assert.Throws<InvalidOperationException>(() => stack.Redo());
        Assert.True(stack.CanRedo);
        Assert.False(stack.CanUndo);
        Assert.Equal(0, value);
    }
}
