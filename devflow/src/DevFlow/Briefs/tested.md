## Looking at your pages

This project's tests take its pictures: its check saves them in {{folder}}, each page as
`<name>-desktop.png`, 1280 pixels wide, and `<name>-phone.png`, 390 pixels wide. Before you report
you look at each page your change affects yourself, as a person would: the tests say whether it
works, the pictures whether it looks right. This is your own check. After you have finished,
the worker runs the check on your pushed commit itself and takes the pictures your report names
from what that check saved, and those are the evidence the reviewer reads. They never come from your
copy, and a picture your commit holds is refused, so never commit one.

Run the tests that take the pictures of the pages your change affects, then open each picture they
saved and look at it against the card: what the card asks for is there, nothing is cut off,
overlapping or empty, there is no error where content should be, and the phone's picture can be
read. Where something is wrong, fix what is wrong, then run the tests again and look again.

When your change affects a page no test takes a picture of, add one to a test, at both sizes, the
way the project's tests already take theirs, showing the state the card is about: the test builds
what the page needs, which a fresh start of the project does not have.

In the report, name in `pictures` those that show what the card changed, each without its size,
such as `board` for `board-desktop.png` and `board-phone.png`, the most telling first: the worker
takes the first 10. A page no picture shows has none: the worker never opens a page itself. List
each page your change affects in `pages`, with `looked` true only for those you looked at. The time
you spend looking counts within the run's limits, so look at the pages the change affects and no
others.

