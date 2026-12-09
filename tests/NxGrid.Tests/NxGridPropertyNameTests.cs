using Bunit;
using NUnit.Framework;
using System.Linq.Expressions;

namespace NxGrid.Tests;

// NxGridColumn.PropertyName names the member Property binds to. See docs/reference.md, "Runtime state".
[TestFixture]
public class NxGridPropertyNameTests : BunitContext
{
    private class Piece
    {
        public string ControlNumber { get; set; } = "";
    }

    private class Row
    {
        public double Weight { get; set; }
        public double Yards { get; set; }
        public Piece Piece { get; set; } = new();
    }

    private IRenderedComponent<NxGridColumn<Row>> RenderColumn(Expression<Func<Row, object?>>? property)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row()])
            .AddChildContent<NxGridColumn<Row>>(col =>
            {
                col.Add(x => x.Title, "Column");
                if (property != null) col.Add(x => x.Property, property);
            }));
        return cut.FindComponent<NxGridColumn<Row>>();
    }

    [Test]
    public void BoxedValueType_GivesMemberName()
    {
        Assert.That(RenderColumn(r => r.Weight).Instance.PropertyName, Is.EqualTo("Weight"));
    }

    [Test]
    public void NestedPath_GivesLastMember()
    {
        Assert.That(RenderColumn(r => r.Piece.ControlNumber).Instance.PropertyName, Is.EqualTo("ControlNumber"));
    }

    [Test]
    public void NoProperty_IsNull()
    {
        Assert.That(RenderColumn(null).Instance.PropertyName, Is.Null);
    }

    [Test]
    public void ComputedExpression_IsNull()
    {
        Assert.That(RenderColumn(r => r.Weight + r.Yards).Instance.PropertyName, Is.Null);
    }

    [Test]
    public void ChangingProperty_UpdatesPropertyName()
    {
        var column = RenderColumn(r => r.Weight);

        column.Render(p => p.Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Yards)));

        Assert.That(column.Instance.PropertyName, Is.EqualTo("Yards"));
    }
}
